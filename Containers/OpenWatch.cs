using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using Alice.Production;
using HarmonyLib;
using UnityEngine;

namespace Alice.Containers
{
    /// <summary>
    /// Makes "press E and nothing happens" self-correcting.
    ///
    /// Vanilla opens a chest by sending RPC_RequestOpen to the ZDO's OWNER, whose own game must answer. When the
    /// owner cannot (it is the server, which never has a live Container; or a player who has wandered off and still
    /// owns it) the request is dropped without a word, and the player presses E again until vanilla hands the chest
    /// to somebody who can answer. Here, if no answer has arrived 0.6 s after the press, Alice asks Wonderland to
    /// hand the chest to this player (the same ForceSendZDO + SetOwner a chest's owner does on RPC_RequestOpen),
    /// waits for the ownership to arrive, and repeats the vanilla request - which now answers locally.
    ///
    /// Everything gates on LinkClient and never fires when vanilla is already working: an answer, an open panel, or
    /// this client already owning the chest ends the watch.
    /// </summary>
    internal static class OpenWatch
    {
        private const float EscalateAfterSeconds = 0.6f;
        private const float GiveUpAfterSeconds = 8f;
        private const float OwnerWaitSeconds = 3f;
        private const float CooldownSeconds = 5f;
        private const float DefaultOpenRange = 8f;

        private sealed class Watch
        {
            public Container Container = null!;
            public float Started;
            public bool Responded;
            public bool Sent;
            public bool Granted;
            public bool RepeatNow;
            public float GrantedAt;
        }

        private static readonly List<Watch> Watches = new List<Watch>();
        private static readonly Dictionary<ZdoRef, float> LastEscalation = new Dictionary<ZdoRef, float>();

        public static void Clear()
        {
            Watches.Clear();
            LastEscalation.Clear();
        }

        public static void Begin(Container container)
        {
            Watches.RemoveAll(w => w.Container == container);
            Watches.Add(new Watch { Container = container, Started = Time.unscaledTime });
        }

        public static void Responded(Container container)
        {
            foreach (Watch w in Watches)
            {
                if (w.Container == container)
                {
                    w.Responded = true;
                }
            }
        }

        public static void Update()
        {
            if (Watches.Count == 0)
            {
                return;
            }
            Player? player = Player.m_localPlayer;
            float now = Time.unscaledTime;
            for (int i = Watches.Count - 1; i >= 0; i--)
            {
                Watch w = Watches[i];
                if (!Step(w, player, now))
                {
                    Watches.RemoveAt(i);
                }
            }
        }

        /// <summary>One tick of one watch. False = the watch is finished and is dropped.</summary>
        private static bool Step(Watch w, Player? player, float now)
        {
            if (w.Container == null || player == null || w.Responded || now - w.Started > GiveUpAfterSeconds)
            {
                return false;
            }
            if (InventoryGui.instance != null && InventoryGui.instance.IsContainerOpen())
            {
                return false; // it opened
            }

            ZNetView? nview = w.Container.m_rootObjectOverride != null
                ? w.Container.m_rootObjectOverride.GetComponent<ZNetView>()
                : w.Container.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
            {
                return false;
            }
            long playerId = Game.instance.GetPlayerProfile().GetPlayerID();

            if (w.Granted)
            {
                if (nview.IsOwner() || w.RepeatNow)
                {
                    // Owned by us now (the server handed it over), or the server says the current owner can serve
                    // it after all (Stale): either way the vanilla request is the right one to repeat.
                    nview.InvokeRPC("RPC_RequestOpen", playerId);
                    return false;
                }
                return now - w.GrantedAt <= OwnerWaitSeconds;
            }
            if (w.Sent)
            {
                return true; // waiting for the server's verdict
            }
            if (now - w.Started < EscalateAfterSeconds)
            {
                return true;
            }

            // The press had a real chance to work. Only step in if we still could and should.
            if (nview.IsOwner())
            {
                // The chest is ours and nobody has answered the press - an owner ALWAYS answers (granted or not), so the press went to whoever owned the chest before: the server,
                // which has no live Container to answer, or a player who has since walked off. Found live (2026-10-11): vanilla hands a server-owned chest to the nearest player
                // within about two seconds, so the chest can become ours between the lost press and this 0.6 s check. Nothing to ask the server for any more - repeat the vanilla
                // request, which now answers locally. If the old owner's answer is merely late the chest is asked for twice, which is harmless.
                LinkClient.Verbose("the chest became ours after the press went unanswered; repeating the open");
                nview.InvokeRPC("RPC_RequestOpen", playerId);
                return false;
            }
            float range = LinkClient.Params.GetF32(ParamKey.OpenRange, DefaultOpenRange);
            if (Vector3.Distance(player.transform.position, w.Container.transform.position) > range)
            {
                return false;
            }
            if (w.Container.m_checkGuardStone && !PrivateArea.CheckAccess(w.Container.transform.position, 0f, flash: false))
            {
                return false;
            }
            if (!w.Container.CheckAccess(playerId))
            {
                return false; // vanilla already told the player it is not theirs
            }
            ZdoRef? id = StationHover.IdOf(nview);
            if (id == null)
            {
                return false;
            }
            if (LastEscalation.TryGetValue(id.Value, out float last) && now - last < CooldownSeconds)
            {
                LinkClient.Verbose("not asking the server about this chest again so soon (it was asked " + (now - last).ToString("0.0") + " s ago)");
                return false;
            }
            LastEscalation[id.Value] = now;

            OpenContainerReq request = new OpenContainerReq { Id = id.Value };
            w.Sent = LinkClient.Request(Op.OpenContainer, request.Write, (status, body) =>
            {
                if (status == Status.Ok || status == Status.Stale)
                {
                    // Ok: the server handed the chest to us. Stale: its owner can serve it, the request was just lost.
                    w.Granted = true;
                    w.RepeatNow = status == Status.Stale;
                    w.GrantedAt = Time.unscaledTime;
                    LinkClient.Verbose(status == Status.Ok ? "the server handed the chest over; repeating the open" : "the chest's owner can serve it; repeating the open");
                }
                else
                {
                    w.Responded = true;
                    if (status == Status.Busy)
                    {
                        StationControls.Toast(AliceText.L("alice_in_use"));
                    }
                }
            });
            return w.Sent;
        }
    }

    /// <summary>The two hooks that start and end a watch.</summary>
    internal static class ContainerOpenPatches
    {
        [HarmonyPatch(typeof(Container), nameof(Container.Interact))]
        internal static class InteractPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Container __instance, Humanoid character, bool hold, bool __result)
            {
                if (!__result || hold || character != Player.m_localPlayer || !LinkClient.Has(Feature.ReliableOpen))
                {
                    return;
                }
                try
                {
                    OpenWatch.Begin(__instance);
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("Container.Interact", ex);
                }
            }
        }

        [HarmonyPatch(typeof(Container), "RPC_OpenResponse")]
        internal static class OpenResponsePatch
        {
            [HarmonyPostfix]
            private static void Postfix(Container __instance)
            {
                OpenWatch.Responded(__instance);
            }
        }
    }
}
