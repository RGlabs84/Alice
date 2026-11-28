using System;
using System.Collections.Generic;
using AliceLink;
using UnityEngine;

namespace Alice.Link
{
    internal enum LinkState
    {
        /// <summary>No Wonderland has spoken to us. Alice sends nothing and patches do nothing.</summary>
        Dormant,

        /// <summary>The server advertised and we answered; waiting for its Welcome.</summary>
        Advertised,

        /// <summary>Handshake complete: features are live.</summary>
        Welcomed,

        /// <summary>The server speaks a protocol we cannot. Stays vanilla for the rest of the session.</summary>
        Incompatible,
    }

    /// <summary>
    /// The client end of the link. A state machine - Dormant, Advertised, Welcomed - that only ever moves because
    /// the SERVER spoke: Alice sends its first message (Hello) in direct answer to an Advertise, never before.
    /// A Wonderland older than the link, a vanilla server or a hosted game all leave it Dormant forever.
    ///
    /// Trust: the only authority is the server. A message is accepted only if the routed-RPC sender is the
    /// server peer, and Wonderland never relays ALICE_* traffic between clients (it consumes it at the
    /// connection it arrived on), so another player cannot forge one. Everything that arrives is parsed
    /// defensively - a bad packet ends in a LinkFormatException that is logged and dropped.
    /// </summary>
    internal static class LinkClient
    {
        /// <summary>Client-local stand-in for "the server never answered" - not a wire value.</summary>
        public const Status TimedOut = (Status)255;

        private const float RequestTimeoutSeconds = 6f;
        private const int MaxPending = 64;
        private const int MaxRequestsPerSecond = 30;

        /// <summary>How long after giving up on a request that asked for it we still recognise its reply (see Request's <c>late</c>).</summary>
        private const float LateKeepSeconds = 60f;

        private const int MaxLate = 64;

        private sealed class Pending
        {
            public Action<Status, LinkReader?> Done = null!;
            public Action<Status, LinkReader?>? Late;
            public float Deadline;
        }

        private sealed class LateEntry
        {
            public Action<Status, LinkReader?> Handler = null!;
            public float Deadline;
        }

        private static readonly Dictionary<uint, Pending> PendingRequests = new Dictionary<uint, Pending>();
        private static readonly Dictionary<uint, LateEntry> LateRequests = new Dictionary<uint, LateEntry>();
        private static readonly List<uint> ExpiredScratch = new List<uint>();
        private static ZRoutedRpc? _registeredOn;
        private static uint _nextId = 1;
        private static uint _nonce;
        private static float _now;
        private static float _windowStart;
        private static int _windowCount;
        private static float _lastWarn = -999f;

        public static LinkState State { get; private set; } = LinkState.Dormant;

        public static bool Active => State == LinkState.Welcomed;

        public static Feature Features { get; private set; }

        public static ParamBag Params { get; private set; } = new ParamBag();

        public static string ServerVersion { get; private set; } = "";

        public static ushort Proto { get; private set; }

        public static event Action? Activated;

        public static event Action? Deactivated;

        public static event Action? ParamsChanged;

        public static bool Has(Feature f) => Active && (Features & f) == f;

        // ---- lifecycle ------------------------------------------------------------------------------------------

        /// <summary>ZNet.Awake postfix. Every world join builds a new ZNet and with it a NEW ZRoutedRpc, so the handler is
        /// registered once per instance (ZRoutedRpc.Register is Dictionary.Add and would throw on a repeat).</summary>
        public static void OnNetCreated(ZNet net)
        {
            Reset("new network session");
            if (net == null || net.IsServer())
            {
                return; // hosting our own world: there is no Wonderland on the other end
            }
            ZRoutedRpc rpc = ZRoutedRpc.instance;
            if (rpc == null || ReferenceEquals(rpc, _registeredOn))
            {
                return;
            }
            rpc.Register<ZPackage>(LinkProtocol.RpcToClient, OnServerMessage);
            _registeredOn = rpc;
        }

        public static void Reset(string why)
        {
            bool wasActive = Active;
            State = LinkState.Dormant;
            Features = Feature.None;
            Params = new ParamBag();
            ServerVersion = "";
            Proto = 0;
            _nonce = 0;
            LateRequests.Clear(); // a new session or an ended link: the server refunds what it holds for us, nothing late can still matter
            if (PendingRequests.Count > 0)
            {
                List<Pending> pending = new List<Pending>(PendingRequests.Values);
                PendingRequests.Clear();
                foreach (Pending p in pending)
                {
                    SafeDone(p, TimedOut, null);
                }
            }
            if (wasActive)
            {
                Verbose("link reset: " + why);
                Deactivated?.Invoke();
            }
        }

        /// <summary>Per-frame housekeeping: request timeouts, and noticing that the network session is gone.</summary>
        public static void Update(float dt)
        {
            _now += dt;
            if (State != LinkState.Dormant && ZNet.instance == null)
            {
                Reset("network session ended");
                return;
            }
            if (LateRequests.Count > 0)
            {
                ExpiredScratch.Clear();
                foreach (KeyValuePair<uint, LateEntry> kv in LateRequests)
                {
                    if (kv.Value.Deadline <= _now)
                    {
                        ExpiredScratch.Add(kv.Key);
                    }
                }
                foreach (uint id in ExpiredScratch)
                {
                    LateRequests.Remove(id);
                }
            }
            if (PendingRequests.Count == 0)
            {
                return;
            }
            ExpiredScratch.Clear();
            foreach (KeyValuePair<uint, Pending> kv in PendingRequests)
            {
                if (kv.Value.Deadline <= _now)
                {
                    ExpiredScratch.Add(kv.Key);
                }
            }
            foreach (uint id in ExpiredScratch)
            {
                if (PendingRequests.TryGetValue(id, out Pending p))
                {
                    PendingRequests.Remove(id);
                    if (p.Late != null && LateRequests.Count < MaxLate)
                    {
                        LateRequests[id] = new LateEntry { Handler = p.Late, Deadline = _now + LateKeepSeconds };
                    }
                    SafeDone(p, TimedOut, null);
                }
            }
        }

        // ---- inbound --------------------------------------------------------------------------------------------

        private static void OnServerMessage(long sender, ZPackage pkg)
        {
            try
            {
                ZNetPeer? server = ZNet.instance != null ? ZNet.instance.GetServerPeer() : null;
                if (server == null || sender != server.m_uid)
                {
                    Verbose("dropped a link message that did not come from the server");
                    return;
                }

                LinkReader r = LinkEnvelope.Open(pkg.GetArray(), out MsgKind kind);
                switch (kind)
                {
                    case MsgKind.Advertise:
                        OnAdvertise(AdvertiseMsg.Read(r));
                        break;
                    case MsgKind.Welcome:
                        OnWelcome(WelcomeMsg.Read(r));
                        break;
                    case MsgKind.Reply:
                        OnReply(r);
                        break;
                    case MsgKind.Push:
                        OnPush(r);
                        break;
                    default:
                        Verbose("dropped a link message of kind " + kind + " (not a server-to-client kind)");
                        break;
                }
            }
            catch (LinkFormatException ex)
            {
                Warn("dropped a malformed link message: " + ex.Message);
            }
            catch (Exception ex)
            {
                Warn("link message handler failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void OnAdvertise(AdvertiseMsg adv)
        {
            if (State == LinkState.Welcomed || State == LinkState.Incompatible)
            {
                return; // a resend after we are already linked (or have given up): nothing to do
            }
            int proto = LinkProtocol.Negotiate(adv.ProtoMin, adv.ProtoMax, LinkProtocol.MinVersion, LinkProtocol.Version);
            if (proto == 0)
            {
                State = LinkState.Incompatible;
                AlicePlugin.Log.LogWarning($"Wonderland {adv.ServerVersion} speaks link protocol {adv.ProtoMin}-{adv.ProtoMax}; this Alice speaks {LinkProtocol.MinVersion}-{LinkProtocol.Version}. Staying vanilla - update Alice (or ask the server owner to update Wonderland).");
                return;
            }
            _nonce = adv.Nonce;
            ServerVersion = adv.ServerVersion;
            State = LinkState.Advertised;
            Verbose($"advertised by Wonderland {adv.ServerVersion} (protocol {adv.ProtoMin}-{adv.ProtoMax}); answering Hello");
            SendRaw(LinkEnvelope.EncodeHello(new HelloMsg
            {
                ClientVersion = AlicePlugin.ModVersion,
                Features = AliceFeatures.Offered(),
                Nonce = _nonce,
            }));
        }

        /// <summary>
        /// A Welcome answers our Hello - and the server re-sends one whenever the negotiated feature set changes
        /// while we are connected (an admin edited its config), so a Welcome in the Welcomed state REPLACES what we
        /// knew rather than being unsolicited. A Welcome we never asked for (Dormant) is still dropped.
        /// </summary>
        private static void OnWelcome(WelcomeMsg welcome)
        {
            if (State != LinkState.Advertised && State != LinkState.Welcomed)
            {
                Verbose("dropped an unsolicited Welcome");
                return;
            }
            if (welcome.Proto == 0)
            {
                // Two meanings, told apart by where we were. Linked: the server switched its Alice link off - go quietly back to vanilla and keep
                // listening, because the same server may advertise again when it is switched back on. Still answering the Hello: the server found
                // no protocol in common, and that will not change for this session.
                bool wasLinked = State == LinkState.Welcomed;
                Reset(wasLinked ? "the server ended the link" : "the server found no protocol in common");
                if (wasLinked)
                {
                    AlicePlugin.Log.LogInfo("Wonderland switched its Alice link off; back to vanilla behaviour. Alice will link again if it is switched back on.");
                }
                else
                {
                    State = LinkState.Incompatible;
                    AlicePlugin.Log.LogWarning("Wonderland found no link protocol in common with this Alice. Staying vanilla.");
                }
                return;
            }
            bool first = State != LinkState.Welcomed;
            Proto = welcome.Proto;
            Features = welcome.Features & AliceFeatures.Offered();
            Params = welcome.Params;
            State = LinkState.Welcomed;
            if (first)
            {
                Activated?.Invoke();
            }
            else
            {
                Verbose($"the server re-sent its Welcome; features are now {Features}");
                ParamsChanged?.Invoke();
            }
        }

        private static void OnReply(LinkReader r)
        {
            uint id = r.U32();
            Status status = (Status)r.U8();
            if (PendingRequests.TryGetValue(id, out Pending p))
            {
                PendingRequests.Remove(id);
                SafeDone(p, status, r);
            }
            else if (LateRequests.TryGetValue(id, out LateEntry late))
            {
                LateRequests.Remove(id);
                try
                {
                    late.Handler(status, r);
                }
                catch (Exception ex)
                {
                    Warn("a late reply handler failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        private static void OnPush(LinkReader r)
        {
            if (!Active)
            {
                return;
            }
            PushEvent evt = (PushEvent)r.U8();
            switch (evt)
            {
                case PushEvent.Config:
                    Params = ParamBag.Read(r);
                    Verbose("server settings updated");
                    ParamsChanged?.Invoke();
                    break;
                case PushEvent.StationChanged:
                    Production.StationCache.Put(StationStatus.Read(r));
                    break;
                case PushEvent.ReleaseOffer:
                    Vacuum.ReleaseResponder.OnOffers(ReleaseOfferEntry.ReadList(r));
                    break;
                case PushEvent.VacuumMoved:
                    Vacuum.VacuumFeedback.OnMoved(VacuumMovedEntry.ReadList(r));
                    break;
                case PushEvent.ContainerPrefsChanged:
                    Containers.ChestSettings.OnChanged(ContainerPrefsChangedMsg.Read(r));
                    break;
            }
        }

        // ---- outbound -------------------------------------------------------------------------------------------

        /// <summary>
        /// Sends a request and calls <paramref name="done"/> with the reply (or TimedOut / null). False = nothing was sent.
        /// <paramref name="late"/>, when given, is for a request whose reply must never be lost even if it arrives after
        /// <paramref name="done"/> was told TimedOut (a reservation: the server has taken materials and holds a ticket that
        /// only the reply names). It gets that reply, if it comes within LateKeepSeconds of the timeout.
        /// </summary>
        public static bool Request(Op op, Action<LinkWriter>? body, Action<Status, LinkReader?> done, Action<Status, LinkReader?>? late = null)
        {
            if (!Active || ZRoutedRpc.instance == null || PendingRequests.Count >= MaxPending || !UnderRateLimit())
            {
                return false;
            }
            uint id = _nextId++;
            if (_nextId == 0)
            {
                _nextId = 1;
            }
            PendingRequests[id] = new Pending { Done = done, Late = late, Deadline = _now + RequestTimeoutSeconds };
            SendRaw(LinkEnvelope.EncodeRequest(id, op, body));
            return true;
        }

        /// <summary>True when a Request made right now would be sent (linked, a free request slot, under the rate limit). Does not count against the limit.</summary>
        public static bool CanRequest()
        {
            if (!Active || ZRoutedRpc.instance == null || PendingRequests.Count >= MaxPending)
            {
                return false;
            }
            return _now - _windowStart >= 1f || _windowCount < MaxRequestsPerSecond;
        }

        private static void SendRaw(byte[] bytes)
        {
            ZRoutedRpc.instance.InvokeRoutedRPC(LinkProtocol.RpcToServer, new ZPackage(bytes));
        }

        private static bool UnderRateLimit()
        {
            if (_now - _windowStart >= 1f)
            {
                _windowStart = _now;
                _windowCount = 0;
            }
            return ++_windowCount <= MaxRequestsPerSecond;
        }

        private static void SafeDone(Pending p, Status status, LinkReader? body)
        {
            try
            {
                p.Done(status, body);
            }
            catch (Exception ex)
            {
                Warn("a reply handler failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ---- logging --------------------------------------------------------------------------------------------

        internal static void Verbose(string message)
        {
            if (AliceConfig.VerboseLogging.Value)
            {
                AlicePlugin.Log.LogInfo("[link] " + message);
            }
        }

        private static void Warn(string message)
        {
            float t = Time.unscaledTime;
            if (t - _lastWarn > 10f)
            {
                _lastWarn = t;
                AlicePlugin.Log.LogWarning("[link] " + message);
            }
        }
    }
}
