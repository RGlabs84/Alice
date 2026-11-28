#nullable enable
using AliceLink;

namespace Alice.Vacuum
{
    /// <summary>What a client can see about one offered stack, as plain data (no game types), so the decision runs in tests/LinkTests.</summary>
    internal readonly struct ReleaseFacts
    {
        /// <summary>The ZDO of the stack exists on this client.</summary>
        public readonly bool ZdoExists;

        /// <summary>This client is the ZDO's owner.</summary>
        public readonly bool IsOwner;

        /// <summary>The link is welcomed, a local player exists (alive, not teleporting) and the stack's object is loaded with its ItemDrop.</summary>
        public readonly bool CanJudge;

        /// <summary>The ItemDrop is one the player's own auto-pickup acts on: m_autoPickup, not a piece, not a unique item the player already has.</summary>
        public readonly bool AutoPickupEligible;

        /// <summary>The player pressed E on it and is waiting for the grant (ItemDrop's PickupUpdate is running).</summary>
        public readonly bool PickupPending;

        /// <summary>Metres from the stack's position to the player's position + 1 m up (where Player.AutoPickup measures from).</summary>
        public readonly float DistanceToPlayer;

        /// <summary>Player.m_autoPickupRange.</summary>
        public readonly float AutoPickupRange;

        public ReleaseFacts(bool zdoExists, bool isOwner, bool canJudge, bool autoPickupEligible, bool pickupPending, float distanceToPlayer, float autoPickupRange)
        {
            ZdoExists = zdoExists;
            IsOwner = isOwner;
            CanJudge = canJudge;
            AutoPickupEligible = autoPickupEligible;
            PickupPending = pickupPending;
            DistanceToPlayer = distanceToPlayer;
            AutoPickupRange = autoPickupRange;
        }
    }

    /// <summary>
    /// Whether this client hands an offered ground stack to the server (docs/M3-VACUUM-WIRE.md section 7.1). ZERO ITEM LOSS: the only thing a release changes is
    /// the stack's OWNER, so the worst outcome of any mistake here is a stack that stays on the ground with whoever the game says owns it. The rule that matters
    /// is the last one: a stack the player's own pickup would claim is the player's. Read from the 1.0.17 decompile - Player.AutoPickup runs every physics frame and
    /// calls RequestOwn() on any non-owned auto-pickup-eligible ItemDrop within m_autoPickupRange of the player BEFORE it looks at bag room or weight, so a stack
    /// released inside that radius is asked straight back by the player's own client whatever the bag holds.
    /// </summary>
    internal static class ReleaseRules
    {
        /// <summary>Player.AutoPickup tests colliders (Physics.OverlapSphere), not pivots; this covers an item's extent so a stack just outside the range by its pivot is still treated as inside.</summary>
        public const float ColliderMarginMetres = 0.75f;

        public static ReleaseReason Decide(ReleaseFacts f)
        {
            if (!f.ZdoExists)
            {
                return ReleaseReason.Gone;
            }
            if (!f.IsOwner)
            {
                return ReleaseReason.NotOwner;
            }
            if (!f.CanJudge)
            {
                return ReleaseReason.Busy;
            }
            if (f.PickupPending)
            {
                return ReleaseReason.PlayerOnIt;
            }
            if (f.AutoPickupEligible && f.DistanceToPlayer <= f.AutoPickupRange + ColliderMarginMetres)
            {
                return ReleaseReason.PlayerOnIt;
            }
            return ReleaseReason.None; // None = release it
        }
    }
}
