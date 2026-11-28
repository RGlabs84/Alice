using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using HarmonyLib;
using UnityEngine;

namespace Alice.Vacuum
{
    /// <summary>
    /// "Look here": tells the server about ground items THIS client has just created (mining, chopping, kills, a drop), so its vacuum looks at them now instead of on its
    /// next pass. It is a hint and nothing more - the server checks that this client really owns each id and applies every vacuum rule as always; Alice never touches an item.
    /// Batched (at most 16 ids, at most one request per quarter second), fire and forget: a lost nudge costs nothing, the vacuum's own pass catches the item.
    /// </summary>
    internal static class Nudge
    {
        private const float BatchSeconds = 0.25f;
        private const int MaxPending = 64;

        /// <summary>A drop counts as new for this long after the game stamped its spawn time.</summary>
        private const double NewForSeconds = 2.0;

        private static readonly List<ZDOID> Pending = new List<ZDOID>();
        private static float _nextSend;

        private static bool Live() => LinkClient.Has(Feature.VacuumCoop) && AliceConfig.VacuumNudge.Value && (VacuumFeedback.ServerFlags & VacuumFlag.Nudge) != 0;

        public static void Clear() => Pending.Clear();

        /// <summary>Called from the ItemDrop.Awake postfix for every item object the game creates or loads.</summary>
        public static void Note(ItemDrop drop)
        {
            if (!Live() || drop.IsPiece())
            {
                return;
            }
            ZNetView? nview = drop.m_nview;
            if (nview == null || !nview.IsValid() || !nview.IsOwner() || ZNet.instance == null)
            {
                return;
            }
            ZDO zdo = nview.GetZDO();
            long ticks = zdo.GetLong(ZDOVars.s_spawnTime, 0L);
            if (ticks <= 0L)
            {
                return;
            }
            double age = (ZNet.instance.GetTime() - new DateTime(ticks)).TotalSeconds;
            if (age < -NewForSeconds || age > NewForSeconds)
            {
                return; // loaded from an earlier session or area, not made just now
            }
            if (Pending.Count < MaxPending && !Pending.Contains(zdo.m_uid))
            {
                Pending.Add(zdo.m_uid);
            }
        }

        public static void Update()
        {
            if (Pending.Count == 0)
            {
                return;
            }
            if (!Live())
            {
                Pending.Clear();
                return;
            }
            float now = Time.unscaledTime;
            if (now < _nextSend || !LinkClient.CanRequest())
            {
                return;
            }

            VacuumNudgeReq request = new VacuumNudgeReq();
            int used = 0;
            while (used < Pending.Count && request.Ids.Count < VacuumNudgeReq.MaxIds)
            {
                ZDOID id = Pending[used++];
                ZDO? zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(id) : null;
                if (zdo != null && zdo.IsOwner())
                {
                    request.Ids.Add(new ZdoRef(id.UserID, id.ID)); // still there and still ours (it may already have been picked up)
                }
            }
            Pending.RemoveRange(0, used);
            if (request.Ids.Count == 0)
            {
                return;
            }
            _nextSend = now + BatchSeconds;
            int sent = request.Ids.Count;
            LinkClient.Request(Op.VacuumNudge, request.Write, (status, body) =>
            {
                if (status == Status.Ok && body != null)
                {
                    LinkClient.Verbose($"nudged {sent} item(s); the server took {VacuumNudgeReply.Read(body).Accepted}");
                }
            });
        }
    }

    internal static class NudgePatches
    {
        [HarmonyPatch(typeof(ItemDrop), "Awake")]
        internal static class ItemDropAwake
        {
            [HarmonyPostfix]
            private static void Postfix(ItemDrop __instance)
            {
                try
                {
                    Nudge.Note(__instance);
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("vacuum nudge", ex);
                }
            }
        }
    }
}
