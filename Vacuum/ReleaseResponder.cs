using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using UnityEngine;

namespace Alice.Vacuum
{
    /// <summary>
    /// Answers the server's ReleaseOffers (Push ReleaseOffer -> Op.ReleaseAnswer; docs/M3-VACUUM-WIRE.md). The server offers a ground stack this client owns; this
    /// decides, in the frame the push is handled, whether handing it over is safe, and does the one thing a release is: it makes the SERVER the owner of the stack's ZDO
    /// and sends that ZDO at once. Nothing else - Alice never moves, edits or destroys an item (ZERO ITEM LOSS: the worst a mistake here can do is leave a ground stack
    /// with whoever the game says owns it). The server moves the stack only on its own proof (its copy of the ZDO shows it as owner at a revision no older than the
    /// one answered), so an answer is a hint; a refusal leaves the stack to today's claim path.
    /// </summary>
    internal static class ReleaseResponder
    {
        public static bool Live() => LinkClient.Has(Feature.VacuumCoop) && AliceConfig.VacuumCooperation.Value;

        public static void OnOffers(List<ReleaseOfferEntry> offers)
        {
            if (!Live() || offers.Count == 0)
            {
                return;
            }
            if (!LinkClient.CanRequest())
            {
                // The answer could not be sent. Judging anyway would release stacks nobody was told about, so judge nothing: the server's offers
                // expire on their own and the stacks keep their owner.
                LinkClient.Verbose($"ignored {offers.Count} release offer(s): no room to answer");
                return;
            }

            List<ReleaseAnswerEntry> answers = new List<ReleaseAnswerEntry>(offers.Count);
            int released = 0;
            foreach (ReleaseOfferEntry offer in offers)
            {
                ReleaseAnswerEntry answer = Answer(offer);
                answers.Add(answer);
                released += answer.Released ? 1 : 0;
            }

            if (LinkClient.Request(Op.ReleaseAnswer, w => ReleaseAnswerEntry.WriteList(w, answers), (status, body) =>
            {
                if (status != Status.Ok)
                {
                    LinkClient.Verbose("the server answered our release answer with " + status);
                }
            }))
            {
                LinkClient.Verbose($"answered {answers.Count} release offer(s): {released} released, {answers.Count - released} kept");
            }
        }

        private static ReleaseAnswerEntry Answer(ReleaseOfferEntry offer)
        {
            // Anything unexpected is a refusal - "Busy": we could not judge.
            ReleaseAnswerEntry entry = new ReleaseAnswerEntry { OfferId = offer.OfferId, Id = offer.Id, Released = false, Reason = ReleaseReason.Busy };
            try
            {
                ZDOMan? zdoMan = ZDOMan.instance;
                ZNetScene? scene = ZNetScene.instance;
                ZNetPeer? server = ZNet.instance != null ? ZNet.instance.GetServerPeer() : null;
                if (zdoMan == null || scene == null || server == null)
                {
                    return entry;
                }

                ZDO? zdo = zdoMan.GetZDO(new ZDOID(offer.Id.User, offer.Id.Id));
                bool exists = zdo != null;
                bool isOwner = exists && zdo!.IsOwner();
                GameObject? instance = exists ? scene.FindInstance(zdo!.m_uid) : null;
                ItemDrop? drop = instance != null ? instance.GetComponent<ItemDrop>() : null;
                Player? player = Player.m_localPlayer;
                bool canJudge = LinkClient.Active && player != null && drop != null && !player.IsDead() && !player.IsTeleporting();

                bool eligible = false;
                bool pending = false;
                float distance = float.MaxValue;
                float range = 2f;
                if (canJudge)
                {
                    range = player!.m_autoPickupRange;
                    eligible = drop!.m_autoPickup && !drop.IsPiece() && !player.HaveUniqueKey(drop.m_itemData.m_shared.m_name);
                    pending = drop.IsInvoking("PickupUpdate");
                    distance = Vector3.Distance(drop.transform.position, player.transform.position + Vector3.up);
                }

                ReleaseReason verdict = ReleaseRules.Decide(new ReleaseFacts(exists, isOwner, canJudge, eligible, pending, distance, range));
                if (verdict != ReleaseReason.None)
                {
                    entry.Reason = verdict;
                    return entry;
                }

                // The release. Order matters and is the server's contract: set the owner, send the ZDO, THEN read the revisions the proof needs.
                long serverId = server.m_uid;
                zdo!.SetOwner(serverId);
                zdoMan.ForceSendZDO(serverId, zdo.m_uid);
                entry.OwnerRevision = zdo.OwnerRevision;
                entry.DataRevision = zdo.DataRevision;
                entry.Reason = ReleaseReason.None;
                entry.Released = true;
                return entry;
            }
            catch (Exception ex)
            {
                // If this threw after SetOwner the stack is an ordinary server-owned ground stack: the claim path or vanilla's hand-back deals with it, nothing is lost.
                AlicePlugin.Instance.Report("vacuum release", ex);
                return entry;
            }
        }
    }
}
