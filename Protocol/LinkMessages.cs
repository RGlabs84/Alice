#nullable enable
using System;
using System.Collections.Generic;

namespace AliceLink
{
    /// <summary>
    /// Framing. Every message is: magic byte, kind byte, then the body. One datagram is one message, so a
    /// body needs no length prefix of its own - whatever follows the header is the body.
    /// </summary>
    public static class LinkEnvelope
    {
        public static LinkWriter Begin(MsgKind kind) => new LinkWriter().U8(LinkProtocol.Magic).U8((byte)kind);

        /// <summary>Checks the magic byte and returns a reader positioned at the body.</summary>
        public static LinkReader Open(byte[] data, out MsgKind kind)
        {
            LinkReader r = new LinkReader(data);
            if (r.Remaining < 2 || r.U8() != LinkProtocol.Magic)
            {
                throw new LinkFormatException("not an Alice message");
            }
            kind = (MsgKind)r.U8();
            return r;
        }

        public static byte[] EncodeAdvertise(AdvertiseMsg m)
        {
            LinkWriter w = Begin(MsgKind.Advertise);
            m.Write(w);
            return w.ToArray();
        }

        public static byte[] EncodeHello(HelloMsg m)
        {
            LinkWriter w = Begin(MsgKind.Hello);
            m.Write(w);
            return w.ToArray();
        }

        public static byte[] EncodeWelcome(WelcomeMsg m)
        {
            LinkWriter w = Begin(MsgKind.Welcome);
            m.Write(w);
            return w.ToArray();
        }

        public static byte[] EncodeRequest(uint id, Op op, Action<LinkWriter>? body = null)
        {
            LinkWriter w = Begin(MsgKind.Request).U32(id).U8((byte)op);
            body?.Invoke(w);
            return w.ToArray();
        }

        public static byte[] EncodeReply(uint id, Status status, Action<LinkWriter>? body = null)
        {
            LinkWriter w = Begin(MsgKind.Reply).U32(id).U8((byte)status);
            body?.Invoke(w);
            return w.ToArray();
        }

        public static byte[] EncodePush(PushEvent evt, Action<LinkWriter>? body = null)
        {
            LinkWriter w = Begin(MsgKind.Push).U8((byte)evt);
            body?.Invoke(w);
            return w.ToArray();
        }
    }

    /// <summary>Server to client, sent first and unprompted. A client that never hears it never speaks.</summary>
    public sealed class AdvertiseMsg
    {
        public ushort ProtoMin = LinkProtocol.MinVersion;
        public ushort ProtoMax = LinkProtocol.Version;
        public string ServerVersion = "";

        /// <summary>Random per connection. Hello must echo it, so only a client that was actually advertised to can complete the handshake.</summary>
        public uint Nonce;

        public void Write(LinkWriter w) => w.U16(ProtoMin).U16(ProtoMax).Str(ServerVersion, 64).U32(Nonce);

        public static AdvertiseMsg Read(LinkReader r) => new AdvertiseMsg
        {
            ProtoMin = r.U16(),
            ProtoMax = r.U16(),
            ServerVersion = r.Str(64),
            Nonce = r.U32(),
        };
    }

    /// <summary>Client to server, the answer to an Advertise.</summary>
    public sealed class HelloMsg
    {
        public ushort ProtoMin = LinkProtocol.MinVersion;
        public ushort ProtoMax = LinkProtocol.Version;
        public string ClientVersion = "";
        public Feature Features;
        public uint Nonce;

        public void Write(LinkWriter w) => w.U16(ProtoMin).U16(ProtoMax).Str(ClientVersion, 64).U32((uint)Features).U32(Nonce);

        public static HelloMsg Read(LinkReader r) => new HelloMsg
        {
            ProtoMin = r.U16(),
            ProtoMax = r.U16(),
            ClientVersion = r.Str(64),
            Features = (Feature)r.U32(),
            Nonce = r.U32(),
        };
    }

    /// <summary>Server to client. Proto 0 means "no common version": the client stays vanilla and says why once.</summary>
    public sealed class WelcomeMsg
    {
        public ushort Proto;
        public Feature Features;
        public ParamBag Params = new ParamBag();

        public void Write(LinkWriter w)
        {
            w.U16(Proto).U32((uint)Features);
            Params.Write(w);
        }

        public static WelcomeMsg Read(LinkReader r) => new WelcomeMsg
        {
            Proto = r.U16(),
            Features = (Feature)r.U32(),
            Params = ParamBag.Read(r),
        };
    }

    /// <summary>One entry of the container size table: the grid a player-built container prefab should have.</summary>
    public readonly struct ContainerSpec
    {
        public readonly string Prefab;
        public readonly byte Width;
        public readonly byte Height;

        public ContainerSpec(string prefab, byte width, byte height)
        {
            Prefab = prefab;
            Width = width;
            Height = height;
        }
    }

    /// <summary>
    /// The server's settings as tag-length-value entries. This is how the link grows without a version bump:
    /// a newer server adds a key, an older client skips it; a newer client asks for a key an older server
    /// never sent and gets its default. Typed getters never throw - a damaged optional entry reads as absent.
    /// </summary>
    public sealed class ParamBag
    {
        private readonly SortedDictionary<byte, byte[]> _d = new SortedDictionary<byte, byte[]>();

        public int Count => _d.Count;

        public bool Has(ParamKey key) => _d.ContainsKey((byte)key);

        public ParamBag SetBlob(ParamKey key, byte[] blob)
        {
            if (blob.Length > LinkLimits.MaxParamBlob)
            {
                throw new ArgumentException("param " + key + " of " + blob.Length + " bytes exceeds the limit of " + LinkLimits.MaxParamBlob);
            }
            _d[(byte)key] = blob;
            return this;
        }

        public ParamBag SetF32(ParamKey key, float v) => SetBlob(key, new LinkWriter(4).F32(v).ToArray());

        public ParamBag SetU16(ParamKey key, ushort v) => SetBlob(key, new LinkWriter(2).U16(v).ToArray());

        public float GetF32(ParamKey key, float fallback)
        {
            try
            {
                return _d.TryGetValue((byte)key, out byte[]? b) && b.Length >= 4 ? new LinkReader(b).F32() : fallback;
            }
            catch (LinkFormatException)
            {
                return fallback;
            }
        }

        public ushort GetU16(ParamKey key, ushort fallback)
        {
            try
            {
                return _d.TryGetValue((byte)key, out byte[]? b) && b.Length >= 2 ? new LinkReader(b).U16() : fallback;
            }
            catch (LinkFormatException)
            {
                return fallback;
            }
        }

        public ParamBag SetI32(ParamKey key, int v) => SetBlob(key, new LinkWriter(4).I32(v).ToArray());

        public int GetI32(ParamKey key, int fallback)
        {
            try
            {
                return _d.TryGetValue((byte)key, out byte[]? b) && b.Length >= 4 ? new LinkReader(b).I32() : fallback;
            }
            catch (LinkFormatException)
            {
                return fallback;
            }
        }

        /// <summary>A list of prefab hashes (string.GetStableHashCode of the prefab name): CraftSources.</summary>
        public ParamBag SetHashes(ParamKey key, ICollection<int> hashes)
        {
            LinkWriter w = new LinkWriter(hashes.Count * 4 + 4).Count(hashes.Count);
            foreach (int h in hashes)
            {
                w.I32(h);
            }
            return SetBlob(key, w.ToArray());
        }

        /// <summary>The hash list under <paramref name="key"/>, or null when the server did not send one (or it is damaged).</summary>
        public HashSet<int>? GetHashes(ParamKey key)
        {
            try
            {
                if (!_d.TryGetValue((byte)key, out byte[]? b))
                {
                    return null;
                }
                LinkReader r = new LinkReader(b);
                int n = r.Count();
                HashSet<int> set = new HashSet<int>();
                for (int i = 0; i < n; i++)
                {
                    set.Add(r.I32());
                }
                return set;
            }
            catch (LinkFormatException)
            {
                return null;
            }
        }

        public ParamBag SetSpecs(IList<ContainerSpec> specs)
        {
            LinkWriter w = new LinkWriter(specs.Count * 24 + 4).Count(specs.Count);
            foreach (ContainerSpec s in specs)
            {
                w.Str(s.Prefab, 96).U8(s.Width).U8(s.Height);
            }
            return SetBlob(ParamKey.ContainerSpecs, w.ToArray());
        }

        public List<ContainerSpec> GetSpecs()
        {
            List<ContainerSpec> result = new List<ContainerSpec>();
            try
            {
                if (_d.TryGetValue((byte)ParamKey.ContainerSpecs, out byte[]? b))
                {
                    LinkReader r = new LinkReader(b);
                    int n = r.Count();
                    for (int i = 0; i < n; i++)
                    {
                        result.Add(new ContainerSpec(r.Str(96), r.U8(), r.U8()));
                    }
                }
            }
            catch (LinkFormatException)
            {
                result.Clear();
            }
            return result;
        }

        public void Write(LinkWriter w)
        {
            w.U16((ushort)_d.Count);
            foreach (KeyValuePair<byte, byte[]> kv in _d)
            {
                w.U8(kv.Key).Bytes(kv.Value);
            }
        }

        public static ParamBag Read(LinkReader r)
        {
            ParamBag bag = new ParamBag();
            int n = r.U16();
            if (n > 255)
            {
                throw new LinkFormatException("param bag of " + n + " entries");
            }
            for (int i = 0; i < n; i++)
            {
                byte key = r.U8();
                bag._d[key] = r.Bytes(LinkLimits.MaxParamBlob);
            }
            return bag;
        }
    }

    /// <summary>What the auto-supply knows about one station - enough for a hover line and a panel row.</summary>
    public sealed class StationStatus
    {
        public ZdoRef Id;
        public string Prefab = "";
        public StationKind Kind;
        public StationFlags Flags;
        public StationReason Reason;

        /// <summary>Seconds since Reason was recorded; 0xFFFF when never (since the server started).</summary>
        public ushort NoteAgeSeconds = ushort.MaxValue;

        public float X;
        public float Y;
        public float Z;

        public bool Enabled => (Flags & StationFlags.Enabled) != 0;

        public bool FuelOn => (Flags & StationFlags.FuelOn) != 0;

        public bool OreOn => (Flags & StationFlags.OreOn) != 0;

        public void Write(LinkWriter w)
        {
            w.Ref(Id).Str(Prefab, 96).U8((byte)Kind).U8((byte)Flags).U8((byte)Reason).U16(NoteAgeSeconds).Vec3(X, Y, Z);
        }

        public static StationStatus Read(LinkReader r)
        {
            StationStatus s = new StationStatus
            {
                Id = r.Ref(),
                Prefab = r.Str(96),
                Kind = (StationKind)r.U8(),
                Flags = (StationFlags)r.U8(),
                Reason = (StationReason)r.U8(),
                NoteAgeSeconds = r.U16(),
            };
            r.Vec3(out s.X, out s.Y, out s.Z);
            return s;
        }

        public static void WriteList(LinkWriter w, IList<StationStatus> list)
        {
            w.Count(list.Count);
            foreach (StationStatus s in list)
            {
                s.Write(w);
            }
        }

        public static List<StationStatus> ReadList(LinkReader r)
        {
            int n = r.Count();
            List<StationStatus> list = new List<StationStatus>(n);
            for (int i = 0; i < n; i++)
            {
                list.Add(Read(r));
            }
            return list;
        }
    }

    /// <summary>QueryStations body. Mode 0 asks for the stations around the player (the server centres it on the player's own position, never a position the client names); mode 1 asks for specific ones.</summary>
    public sealed class QueryStationsReq
    {
        public const byte ModeAround = 0;
        public const byte ModeIds = 1;

        public byte Mode;
        public float Radius;
        public List<ZdoRef> Ids = new List<ZdoRef>();

        public void Write(LinkWriter w)
        {
            w.U8(Mode).F32(Radius).Count(Ids.Count);
            foreach (ZdoRef id in Ids)
            {
                w.Ref(id);
            }
        }

        public static QueryStationsReq Read(LinkReader r)
        {
            QueryStationsReq q = new QueryStationsReq { Mode = r.U8(), Radius = r.F32() };
            int n = r.Count();
            for (int i = 0; i < n; i++)
            {
                q.Ids.Add(r.Ref());
            }
            return q;
        }
    }

    /// <summary>
    /// SetStationPrefs body. For every bit set in Mask the station either takes the matching bit of Values or,
    /// when Toggle is set, has that bit flipped (Values is then ignored). Bits outside the mask are untouched.
    /// A key press asks for a toggle rather than "set to the opposite of what I last saw", so two players
    /// pressing at once, or a stale hover cache, can never leave the station in a state nobody asked for.
    /// </summary>
    public sealed class SetStationPrefsReq
    {
        public ZdoRef Id;
        public StationFlags Mask;
        public StationFlags Values;
        public bool Toggle;

        public void Write(LinkWriter w) => w.Ref(Id).U8((byte)Mask).U8((byte)Values).Bool(Toggle);

        public static SetStationPrefsReq Read(LinkReader r) => new SetStationPrefsReq
        {
            Id = r.Ref(),
            Mask = (StationFlags)r.U8(),
            Values = (StationFlags)r.U8(),
            Toggle = r.Bool(),
        };
    }

    /// <summary>SetStationsInArea body. The area is centred on the requesting player.</summary>
    public sealed class SetStationsInAreaReq
    {
        public AreaAction Action;
        public float Radius;

        public void Write(LinkWriter w) => w.U8((byte)Action).F32(Radius);

        public static SetStationsInAreaReq Read(LinkReader r) => new SetStationsInAreaReq
        {
            Action = (AreaAction)r.U8(),
            Radius = r.F32(),
        };
    }

    public sealed class OpenContainerReq
    {
        public ZdoRef Id;

        public void Write(LinkWriter w) => w.Ref(Id);

        public static OpenContainerReq Read(LinkReader r) => new OpenContainerReq { Id = r.Ref() };
    }

    /// <summary>One line of a craft reservation: how much of one item, named by its shared-name token ("$item_wood").</summary>
    public sealed class CraftNeed
    {
        /// <summary>A recipe has a handful of materials; anything beyond this is not a recipe.</summary>
        public const int MaxLines = 32;

        public string Item = "";
        public ushort Amount;

        public void Write(LinkWriter w) => w.Str(Item, 96).U16(Amount);

        public static CraftNeed Read(LinkReader r) => new CraftNeed { Item = r.Str(96), Amount = r.U16() };

        public static void WriteList(LinkWriter w, IList<CraftNeed> list)
        {
            if (list.Count > MaxLines)
            {
                throw new ArgumentException("craft list of " + list.Count + " lines exceeds the limit of " + MaxLines);
            }
            w.Count(list.Count);
            foreach (CraftNeed n in list)
            {
                n.Write(w);
            }
        }

        public static List<CraftNeed> ReadList(LinkReader r)
        {
            int n = r.Count(MaxLines);
            List<CraftNeed> list = new List<CraftNeed>(n);
            for (int i = 0; i < n; i++)
            {
                list.Add(Read(r));
            }
            return list;
        }
    }

    /// <summary>
    /// CraftReserve body. The station is where the chest search is centred (the player's own position when the recipe has no
    /// station, and always for Build; Station is then none). Purpose is a trailing byte, absent = Craft, so a writer that
    /// predates it still reads as a plain craft.
    /// </summary>
    public sealed class CraftReserveReq
    {
        /// <summary>Most chests one request may name: the server reads at most this many per request anyway.</summary>
        public const int MaxHints = 48;

        public ZdoRef Station;
        public List<CraftNeed> Needs = new List<CraftNeed>();
        public CraftPurpose Purpose = CraftPurpose.Craft;

        /// <summary>
        /// Optional (Alice 0.15.1+, after Purpose): the chests the client counted these materials in, in the order it would take them.
        /// The server reads them first and then the rest nearest first. A HINT, never a permission: every named chest passes the same
        /// checks as any other, and one the server would not use is ignored. An older server stops reading after Purpose.
        /// </summary>
        public List<ZdoRef> Hints = new List<ZdoRef>();

        public void Write(LinkWriter w)
        {
            w.Ref(Station);
            CraftNeed.WriteList(w, Needs);
            w.U8((byte)Purpose);
            if (Hints.Count > 0)
            {
                if (Hints.Count > MaxHints)
                {
                    throw new ArgumentException("craft request naming " + Hints.Count + " chests exceeds the limit of " + MaxHints);
                }
                w.Count(Hints.Count);
                foreach (ZdoRef hint in Hints)
                {
                    w.Ref(hint);
                }
            }
        }

        public static CraftReserveReq Read(LinkReader r)
        {
            CraftReserveReq req = new CraftReserveReq
            {
                Station = r.Ref(),
                Needs = CraftNeed.ReadList(r),
            };
            req.Purpose = r.Remaining > 0 ? (CraftPurpose)r.U8() : CraftPurpose.Craft;
            if (r.Remaining > 0)
            {
                int n = r.Count(MaxHints);
                for (int i = 0; i < n; i++)
                {
                    req.Hints.Add(r.Ref());
                }
            }
            return req;
        }
    }

    /// <summary>
    /// CraftReserve reply on Ok: the escrow ticket, and an ECHO of exactly what the server took out of the chests. The client
    /// must not rely on the ticket past ExpiresSeconds, and it checks Taken against what it asked for: anything other than an
    /// exact match is refunded in full and the craft is abandoned (a server that took less would have the client create items
    /// from nothing; one that took more would lose the excess when the escrow is committed).
    /// </summary>
    public sealed class CraftReserveReply
    {
        public uint Id;
        public ushort ExpiresSeconds;
        public List<CraftNeed> Taken = new List<CraftNeed>();

        public void Write(LinkWriter w)
        {
            w.U32(Id).U16(ExpiresSeconds);
            CraftNeed.WriteList(w, Taken);
        }

        public static CraftReserveReply Read(LinkReader r) => new CraftReserveReply
        {
            Id = r.U32(),
            ExpiresSeconds = r.U16(),
            Taken = CraftNeed.ReadList(r),
        };
    }

    /// <summary>CraftCommit / CraftCancel body.</summary>
    public sealed class CraftTicketReq
    {
        public uint Id;

        public void Write(LinkWriter w) => w.U32(Id);

        public static CraftTicketReq Read(LinkReader r) => new CraftTicketReq { Id = r.U32() };
    }

    // ================================================================================================================
    // M3 - vacuum cooperation. Layouts: docs/M3-VACUUM-WIRE.md. Every list below has its own ceiling, enforced by
    // the writer (ArgumentException: a bug) and by the reader (LinkFormatException: hostile input).
    // ================================================================================================================

    /// <summary>Push ReleaseOffer, one entry per ground stack: the offer's id (the server's, per session, increasing) and the stack's ZDOID. Nothing else.</summary>
    public sealed class ReleaseOfferEntry
    {
        public const int MaxPerMessage = 16;

        public uint OfferId;
        public ZdoRef Id;

        public void Write(LinkWriter w) => w.U32(OfferId).Ref(Id);

        public static ReleaseOfferEntry Read(LinkReader r) => new ReleaseOfferEntry { OfferId = r.U32(), Id = r.Ref() };

        public static void WriteList(LinkWriter w, IList<ReleaseOfferEntry> list)
        {
            if (list.Count > MaxPerMessage)
            {
                throw new ArgumentException("release offer list of " + list.Count + " entries exceeds the limit of " + MaxPerMessage);
            }
            w.Count(list.Count);
            foreach (ReleaseOfferEntry e in list)
            {
                e.Write(w);
            }
        }

        public static List<ReleaseOfferEntry> ReadList(LinkReader r)
        {
            int n = r.Count(MaxPerMessage);
            List<ReleaseOfferEntry> list = new List<ReleaseOfferEntry>(n);
            for (int i = 0; i < n; i++)
            {
                list.Add(Read(r));
            }
            return list;
        }
    }

    /// <summary>
    /// ReleaseAnswer body, one entry per offered stack, in the order offered. When Released, OwnerRevision and DataRevision are the
    /// ZDO's revisions read AFTER the owner was set to the server (the server's proof needs both); otherwise they are 0 and
    /// Reason says why not. The server believes nothing here beyond "this client says it released": its own copy of the ZDO is the proof.
    /// </summary>
    public sealed class ReleaseAnswerEntry
    {
        public const int MaxPerMessage = 16;

        public uint OfferId;
        public ZdoRef Id;
        public bool Released;
        public ushort OwnerRevision;
        public uint DataRevision;
        public ReleaseReason Reason;

        public void Write(LinkWriter w) => w.U32(OfferId).Ref(Id).Bool(Released).U16(OwnerRevision).U32(DataRevision).U8((byte)Reason);

        public static ReleaseAnswerEntry Read(LinkReader r) => new ReleaseAnswerEntry
        {
            OfferId = r.U32(),
            Id = r.Ref(),
            Released = r.Bool(),
            OwnerRevision = r.U16(),
            DataRevision = r.U32(),
            Reason = (ReleaseReason)r.U8(),
        };

        public static void WriteList(LinkWriter w, IList<ReleaseAnswerEntry> list)
        {
            if (list.Count > MaxPerMessage)
            {
                throw new ArgumentException("release answer list of " + list.Count + " entries exceeds the limit of " + MaxPerMessage);
            }
            w.Count(list.Count);
            foreach (ReleaseAnswerEntry e in list)
            {
                e.Write(w);
            }
        }

        public static List<ReleaseAnswerEntry> ReadList(LinkReader r)
        {
            int n = r.Count(MaxPerMessage);
            List<ReleaseAnswerEntry> list = new List<ReleaseAnswerEntry>(n);
            for (int i = 0; i < n; i++)
            {
                list.Add(Read(r));
            }
            return list;
        }
    }

    /// <summary>VacuumNudge body: ground ItemDrops this client owns and has just created. Only a hint that makes the server LOOK; every vacuum rule still decides.</summary>
    public sealed class VacuumNudgeReq
    {
        public const int MaxIds = 16;

        public List<ZdoRef> Ids = new List<ZdoRef>();

        public void Write(LinkWriter w)
        {
            if (Ids.Count > MaxIds)
            {
                throw new ArgumentException("nudge of " + Ids.Count + " ids exceeds the limit of " + MaxIds);
            }
            w.Count(Ids.Count);
            foreach (ZdoRef id in Ids)
            {
                w.Ref(id);
            }
        }

        public static VacuumNudgeReq Read(LinkReader r)
        {
            VacuumNudgeReq q = new VacuumNudgeReq();
            int n = r.Count(MaxIds);
            for (int i = 0; i < n; i++)
            {
                q.Ids.Add(r.Ref());
            }
            return q;
        }
    }

    /// <summary>VacuumNudge reply on Ok: how many of the ids the server accepted.</summary>
    public sealed class VacuumNudgeReply
    {
        public byte Accepted;

        public void Write(LinkWriter w) => w.U8(Accepted);

        public static VacuumNudgeReply Read(LinkReader r) => new VacuumNudgeReply { Accepted = r.U8() };
    }

    /// <summary>
    /// One chest's vacuum settings. The defaults ARE today's behaviour (a chest nobody configured collects what it already holds, within
    /// the admin's radius), and the server stores nothing for a chest whose record equals them. Radius 0 = the server's own radius;
    /// the server clamps anything else to [2, ParamKey.VacuumRadius] and answers with the value it stored.
    /// </summary>
    public sealed class ContainerPrefsMsg
    {
        /// <summary>The codec's ceiling on filter tokens; the server's softer limit is ParamKey.PrefsFilterMax.</summary>
        public const int MaxFilterTokens = 32;

        /// <summary>Longest filter token in UTF-8 bytes (a shared-name token such as "$item_wood").</summary>
        public const int MaxTokenBytes = 96;

        public bool VacuumOn = true;
        public VacuumMode Mode = VacuumMode.MatchOnly;
        public float Radius;
        public List<string> Filter = new List<string>();

        public void Write(LinkWriter w)
        {
            if (Filter.Count > MaxFilterTokens)
            {
                throw new ArgumentException("filter of " + Filter.Count + " tokens exceeds the limit of " + MaxFilterTokens);
            }
            w.Bool(VacuumOn).U8((byte)Mode).F32(Radius).Count(Filter.Count);
            foreach (string token in Filter)
            {
                w.Str(token, MaxTokenBytes);
            }
        }

        public static ContainerPrefsMsg Read(LinkReader r)
        {
            ContainerPrefsMsg p = new ContainerPrefsMsg
            {
                VacuumOn = r.Bool(),
                Mode = (VacuumMode)r.U8(),
                Radius = r.F32(),
            };
            int n = r.Count(MaxFilterTokens);
            for (int i = 0; i < n; i++)
            {
                p.Filter.Add(r.Str(MaxTokenBytes));
            }
            return p;
        }
    }

    /// <summary>QueryContainerPrefs body.</summary>
    public sealed class QueryContainerPrefsReq
    {
        public ZdoRef Id;

        public void Write(LinkWriter w) => w.Ref(Id);

        public static QueryContainerPrefsReq Read(LinkReader r) => new QueryContainerPrefsReq { Id = r.Ref() };
    }

    /// <summary>QueryContainerPrefs reply on Ok: whether the asking player may change them, and the record (the defaults for a chest with none).</summary>
    public sealed class ContainerPrefsView
    {
        public bool CanEdit;
        public ContainerPrefsMsg Prefs = new ContainerPrefsMsg();

        public void Write(LinkWriter w)
        {
            w.Bool(CanEdit);
            Prefs.Write(w);
        }

        public static ContainerPrefsView Read(LinkReader r) => new ContainerPrefsView { CanEdit = r.Bool(), Prefs = ContainerPrefsMsg.Read(r) };
    }

    /// <summary>
    /// SetContainerPrefs body. Only the fields whose Mask bit is set are applied; the rest of Prefs is ignored (send defaults). Mask = All replaces the
    /// whole record. Idempotent, never a toggle. The reply (Ok) is a ContainerPrefsMsg: the record AS STORED.
    /// </summary>
    public sealed class SetContainerPrefsReq
    {
        public ZdoRef Id;
        public PrefsField Mask;
        public ContainerPrefsMsg Prefs = new ContainerPrefsMsg();

        public void Write(LinkWriter w)
        {
            w.Ref(Id).U8((byte)Mask);
            Prefs.Write(w);
        }

        public static SetContainerPrefsReq Read(LinkReader r) => new SetContainerPrefsReq
        {
            Id = r.Ref(),
            Mask = (PrefsField)r.U8(),
            Prefs = ContainerPrefsMsg.Read(r),
        };
    }

    /// <summary>Push ContainerPrefsChanged body: another player edited a chest this client may be showing.</summary>
    public sealed class ContainerPrefsChangedMsg
    {
        public ZdoRef Id;
        public ContainerPrefsMsg Prefs = new ContainerPrefsMsg();

        public void Write(LinkWriter w)
        {
            w.Ref(Id);
            Prefs.Write(w);
        }

        public static ContainerPrefsChangedMsg Read(LinkReader r) => new ContainerPrefsChangedMsg { Id = r.Ref(), Prefs = ContainerPrefsMsg.Read(r) };
    }

    // ================================================================================================================
    // R2 - player-reported statistics. Layout: docs/R2-REPORTED-STATS-WIRE.md.
    // ================================================================================================================

    /// <summary>How much one counter rose since the last report the server acknowledged. Never negative, never zero.</summary>
    public sealed class ReportedStatDelta
    {
        public ReportedStat Stat;
        public uint Delta;

        public void Write(LinkWriter w) => w.U8((byte)Stat).U32(Delta);

        public static ReportedStatDelta Read(LinkReader r) => new ReportedStatDelta { Stat = (ReportedStat)r.U8(), Delta = r.U32() };
    }

    /// <summary>
    /// ReportStats body: counter deltas, then the player's top skill (its spaced name and floor level) and the floor-sum of every skill's CURRENT level
    /// (not a delta). TopSkill is empty when unknown. Only ever sent by a player who agreed to share.
    /// </summary>
    public sealed class ReportStatsReq
    {
        public const int MaxStats = 8;
        public const int MaxSkillBytes = 32;

        public List<ReportedStatDelta> Deltas = new List<ReportedStatDelta>();
        public string TopSkill = "";
        public ushort TopSkillLevel;
        public ushort SkillLevelsSum;

        public void Write(LinkWriter w)
        {
            if (Deltas.Count > MaxStats)
            {
                throw new ArgumentException("report of " + Deltas.Count + " stats exceeds the limit of " + MaxStats);
            }
            w.U8((byte)Deltas.Count);
            foreach (ReportedStatDelta d in Deltas)
            {
                d.Write(w);
            }
            w.Str(TopSkill, MaxSkillBytes).U16(TopSkillLevel).U16(SkillLevelsSum);
        }

        public static ReportStatsReq Read(LinkReader r)
        {
            ReportStatsReq q = new ReportStatsReq();
            int n = r.U8();
            if (n > MaxStats)
            {
                throw new LinkFormatException("report of " + n + " stats exceeds the limit of " + MaxStats);
            }
            for (int i = 0; i < n; i++)
            {
                q.Deltas.Add(ReportedStatDelta.Read(r));
            }
            q.TopSkill = r.Str(MaxSkillBytes);
            q.TopSkillLevel = r.U16();
            q.SkillLevelsSum = r.U16();
            return q;
        }
    }

    /// <summary>
    /// Push VacuumMoved, one entry per item type that REALLY moved into a chest (never from an offer): the item's shared-name token, how many,
    /// the receiving chest's prefab hash (the client names it in the player's language) and the distance in metres from the receiving player.
    /// </summary>
    public sealed class VacuumMovedEntry
    {
        public const int MaxPerMessage = 8;

        public string Item = "";
        public ushort Amount;
        public int ChestPrefab;
        public byte DistanceMetres;

        public void Write(LinkWriter w) => w.Str(Item, ContainerPrefsMsg.MaxTokenBytes).U16(Amount).I32(ChestPrefab).U8(DistanceMetres);

        public static VacuumMovedEntry Read(LinkReader r) => new VacuumMovedEntry
        {
            Item = r.Str(ContainerPrefsMsg.MaxTokenBytes),
            Amount = r.U16(),
            ChestPrefab = r.I32(),
            DistanceMetres = r.U8(),
        };

        public static void WriteList(LinkWriter w, IList<VacuumMovedEntry> list)
        {
            if (list.Count > MaxPerMessage)
            {
                throw new ArgumentException("vacuum-moved list of " + list.Count + " entries exceeds the limit of " + MaxPerMessage);
            }
            w.Count(list.Count);
            foreach (VacuumMovedEntry e in list)
            {
                e.Write(w);
            }
        }

        public static List<VacuumMovedEntry> ReadList(LinkReader r)
        {
            int n = r.Count(MaxPerMessage);
            List<VacuumMovedEntry> list = new List<VacuumMovedEntry>(n);
            for (int i = 0; i < n; i++)
            {
                list.Add(Read(r));
            }
            return list;
        }
    }
}
