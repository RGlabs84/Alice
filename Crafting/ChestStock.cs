using System.Collections.Generic;
using AliceLink;
using Alice.Containers;
using Alice.Link;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>
    /// What the chests around the player appear to hold, for the crafting window to show and for Alice to decide
    /// what to ask the server for. ADVISORY ONLY: the server takes the materials out of the chests and is the
    /// authority on whether it can. A wrong guess here costs a polite "not enough in the chests" and nothing else -
    /// no item ever moves because of a number in this class.
    ///
    /// The eligibility rules mirror the server's (Wonderland CompanionCrafting, the contract in Protocol/LinkProtocol.cs above enum Op)
    /// so the two sides agree (0.15.1): the container prefabs the server takes from (ParamKey.CraftSources: player-built, ship holds and
    /// carts included), its privacy rule, nobody has it open, a ship hull no other player is sailing; only stackable materials (max stack
    /// above 1) of quality 1 with no custom data, at the game's world level or higher, and cheated ones only when the server says it takes
    /// them (ParamKey.CraftRules). Who crafted a stack does not matter. A rule missing here would promise materials the server then refuses;
    /// when that still happens, the server's own totals (its Insufficient answer) replace these figures for a few seconds (Correct).
    /// </summary>
    internal static class ChestStock
    {
        private const float RefreshSeconds = 0.75f;
        private const float MovedRefreshMetres = 2f;
        private const float DefaultCraftRange = 20f;

        /// <summary>How long the server's totals from an Insufficient answer stand in for the local count.</summary>
        private const float CorrectionSeconds = 10f;

        private static readonly Dictionary<string, int> Totals = new Dictionary<string, int>();
        private static readonly List<Holding> Holdings = new List<Holding>();
        private static readonly Dictionary<string, int> Corrections = new Dictionary<string, int>();
        private static float _refreshedAt = -999f;
        private static Vector3 _center;
        private static float _correctedUntil = -999f;
        private static Vector3 _correctedAt;
        private static ParamBag? _rulesFrom;
        private static HashSet<int>? _sources;
        private static bool _cheatedCounts;

        /// <summary>One counted container: the ZDO the server knows it by, how far it is, and how much of each item it held in eligible stacks.</summary>
        private sealed class Holding
        {
            public ZDOID Id;
            public float DistanceSqr;
            public readonly Dictionary<string, int> Amounts = new Dictionary<string, int>();
        }

        public static float Range => LinkClient.Params.GetF32(ParamKey.CraftRange, DefaultCraftRange);

        public static void Clear()
        {
            Totals.Clear();
            Holdings.Clear();
            Corrections.Clear();
            _refreshedAt = -999f;
            _correctedUntil = -999f;
            _rulesFrom = null;
        }

        /// <summary>The player's own position, or the crafting station's when the recipe has one - where the server also centres its search.</summary>
        public static Vector3 CenterFor(Player player, CraftingStation? station)
        {
            return station != null ? station.transform.position : player.transform.position;
        }

        /// <summary>How many of this item (by shared-name token) the chests near <paramref name="center"/> appear to hold.</summary>
        public static int Count(string sharedName, Vector3 center)
        {
            Refresh(center);
            if (Time.unscaledTime < _correctedUntil && (center - _correctedAt).sqrMagnitude < MovedRefreshMetres * MovedRefreshMetres
                && Corrections.TryGetValue(sharedName, out int truth))
            {
                return truth; // the server counted these chests a moment ago and its answer is the one that decides
            }
            return Totals.TryGetValue(sharedName, out int n) ? n : 0;
        }

        /// <summary>
        /// The server answered a reservation with Insufficient and its own totals per item (what it would take from the chests around the
        /// same place). Those figures replace the local count of those items for <see cref="CorrectionSeconds"/>, so the menu stops offering
        /// what the server just refused. Display only, like everything here.
        /// </summary>
        public static void Correct(IEnumerable<CraftNeed> serverTotals)
        {
            Corrections.Clear();
            foreach (CraftNeed line in serverTotals)
            {
                if (!string.IsNullOrEmpty(line.Item))
                {
                    Corrections[line.Item] = line.Amount;
                }
            }
            _correctedAt = _center;
            _correctedUntil = Time.unscaledTime + CorrectionSeconds;
            if (Corrections.Count > 0)
            {
                LinkClient.Verbose("chests: the server's totals replace the local count for " + string.Join(", ", Corrections.Keys));
            }
        }

        /// <summary>
        /// The chests a reservation names for the server to read first: per line, the counted containers holding the most of that item
        /// (nearest first among equals) until the line is covered - the fewest chests that pay for it, so a chest that holds it all is never
        /// crowded out by many nearer ones holding a little (the server reads at most <see cref="CraftReserveReq.MaxHints"/> per request).
        /// From the last refresh, which the caller made a moment ago for the same place.
        /// </summary>
        public static List<ZdoRef> HintsFor(IEnumerable<Need> needs)
        {
            List<ZdoRef> hints = new List<ZdoRef>();
            HashSet<ZDOID> named = new HashSet<ZDOID>();
            foreach (Need need in needs)
            {
                List<Holding> hits = Holdings.FindAll(h => h.Amounts.ContainsKey(need.Item));
                hits.Sort((a, b) =>
                {
                    int byAmount = b.Amounts[need.Item].CompareTo(a.Amounts[need.Item]);
                    return byAmount != 0 ? byAmount : a.DistanceSqr.CompareTo(b.DistanceSqr);
                });
                int covered = 0;
                foreach (Holding holding in hits)
                {
                    if (covered >= need.Amount || hints.Count >= CraftReserveReq.MaxHints)
                    {
                        break;
                    }
                    covered += holding.Amounts[need.Item];
                    if (named.Add(holding.Id))
                    {
                        hints.Add(new ZdoRef(holding.Id.UserID, holding.Id.ID));
                    }
                }
            }
            return hints;
        }

        /// <summary>Reads the server's crafting rules again when its parameters changed (a Welcome or a Config push replaces the bag).</summary>
        private static void ReadRules()
        {
            ParamBag bag = LinkClient.Params;
            if (ReferenceEquals(bag, _rulesFrom))
            {
                return;
            }
            _rulesFrom = bag;
            _sources = bag.GetHashes(ParamKey.CraftSources);
            _cheatedCounts = ((CraftRules)bag.GetU16(ParamKey.CraftRules, 0) & CraftRules.CheatedCounts) != 0;
            _refreshedAt = -999f;
        }

        private static void Refresh(Vector3 center)
        {
            float now = Time.unscaledTime;
            if (now - _refreshedAt < RefreshSeconds && (center - _center).sqrMagnitude < MovedRefreshMetres * MovedRefreshMetres)
            {
                return;
            }
            _refreshedAt = now;
            _center = center;
            Totals.Clear();
            Holdings.Clear();

            if (Game.instance == null)
            {
                return;
            }
            ReadRules();
            float range = Range;
            long playerId = Game.instance.GetPlayerProfile().GetPlayerID();
            HashSet<ZDOID> seen = new HashSet<ZDOID>();
            foreach (Container container in Object.FindObjectsByType<Container>(FindObjectsSortMode.None))
            {
                ZDO? zdo = RootZdo(container);
                if (zdo == null || !seen.Add(zdo.m_uid) || !Usable(container, zdo, center, range, playerId))
                {
                    continue; // one ZDO is one container to the server, however many Container components point at it
                }
                Inventory? inventory = container.GetInventory();
                if (inventory == null)
                {
                    continue;
                }
                Holding holding = new Holding { Id = zdo.m_uid, DistanceSqr = (zdo.GetPosition() - center).sqrMagnitude };
                foreach (ItemDrop.ItemData item in inventory.GetAllItems())
                {
                    if (!Eligible(item))
                    {
                        continue;
                    }
                    string name = item.m_shared.m_name;
                    Totals.TryGetValue(name, out int have);
                    Totals[name] = have + item.m_stack;
                    holding.Amounts.TryGetValue(name, out int here);
                    holding.Amounts[name] = here + item.m_stack;
                }
                if (holding.Amounts.Count > 0)
                {
                    Holdings.Add(holding);
                }
            }
        }

        /// <summary>The ZDO the container's items are saved under: its own, or the parent's for a ship hold, a cart or a child store
        /// (m_rootObjectOverride) - the one the server reads. Container.m_nview already resolves that.</summary>
        private static ZDO? RootZdo(Container container)
        {
            ZNetView? nview = container.m_nview;
            if (nview == null)
            {
                nview = container.m_rootObjectOverride != null ? container.m_rootObjectOverride : container.GetComponentInParent<ZNetView>();
            }
            return nview != null && nview.IsValid() ? nview.GetZDO() : null;
        }

        /// <summary>A stack the server will take (its CompanionCrafting.Refusal is null): stackable material, quality 1, carrying no custom data,
        /// not from a lower world level than this game's, and not cheated unless the server says it takes cheated stacks (ParamKey.CraftRules;
        /// 0.13.2 to 0.15.0 counted them always, and a server that refused them answered with a silent Insufficient). Who made the stack does not
        /// matter (0.15.1): the game stamps a crafter on everything made at a station, nails and bronze included. ADVISORY like everything here.</summary>
        internal static bool Eligible(ItemDrop.ItemData item)
        {
            return Eligible(item, _cheatedCounts);
        }

        /// <summary>The rule itself, with the server's cheated setting passed in (tests/LinkTests use CraftRuleMath for the same logic).</summary>
        internal static bool Eligible(ItemDrop.ItemData item, bool cheatedCounts)
        {
            return item.m_shared != null
                && CraftRuleMath.Takes(item.m_stack, item.m_shared.m_maxStackSize, item.m_quality, item.m_cheated, cheatedCounts,
                    item.m_worldLevel, Game.m_worldLevel, item.m_customData != null ? item.m_customData.Count : 0);
        }

        /// <summary>A container the server would read for this player, found by the component: the overload below with its root ZDO.</summary>
        internal static bool Usable(Container container, Vector3 center, float range, long playerId)
        {
            ReadRules();
            ZDO? zdo = container != null ? RootZdo(container) : null;
            return zdo != null && Usable(container!, zdo, center, range, playerId);
        }

        /// <summary>
        /// Quick stack's chest test, unchanged from 0.15.0 (crafting's rules changed in 0.15.1, quick stack's did not): containers in the
        /// server's size table, not ship holds or carts, in range, nobody has them open, the player may open them.
        /// </summary>
        internal static bool QuickStackUsable(Container container, Vector3 center, float range, long playerId)
        {
            if (container == null || !ContainerSpecs.IsListed(container))
            {
                return false;
            }
            if (container.m_rootObjectOverride != null || container.m_wagon != null)
            {
                return false;
            }
            if ((container.transform.position - center).sqrMagnitude > range * range)
            {
                return false;
            }
            if (container.IsInUse())
            {
                return false;
            }
            ZNetView? nview = container.GetComponent<ZNetView>();
            ZDO? zdo = nview != null ? nview.GetZDO() : null;
            if (zdo == null || zdo.GetInt(ZDOVars.s_inUse) == 1)
            {
                return false;
            }
            if (!container.CheckAccess(playerId))
            {
                return false;
            }
            if (container.m_checkGuardStone && !PrivateArea.CheckAccess(container.transform.position, 0f, flash: false))
            {
                return false;
            }
            return true;
        }

        /// <summary>A container the server would read for this player (CompanionCrafting.Reserve's source checks, as far as a client can see them).</summary>
        internal static bool Usable(Container container, ZDO zdo, Vector3 center, float range, long playerId)
        {
            if (container == null || !IsSource(container, zdo))
            {
                return false; // not a container the server takes from (dungeon chests, tombstones, ...)
            }
            if ((zdo.GetPosition() - center).sqrMagnitude > range * range)
            {
                return false; // the server measures to the ZDO's position, the ship's or the cart's for a hold
            }
            if (container.IsInUse() || zdo.GetInt(ZDOVars.s_inUse) == 1)
            {
                return false; // somebody (maybe a server engine's player) has it open: its contents are in flux
            }
            if (!CraftRuleMath.PrivacyAllows((int)container.m_privacy, zdo.GetLong(ZDOVars.s_creator, 0L), playerId))
            {
                return false; // the server's ContainerAccess: public, or private and yours; never a group chest
            }
            if (container.m_checkGuardStone && !PrivateArea.CheckAccess(zdo.GetPosition(), 0f, flash: false))
            {
                return false;
            }
            if (IsSimulatedByAClient(container, zdo))
            {
                return false; // the server does not write a hull another client is simulating (ShipAttachment.IsSimulatedByClient)
            }
            return true;
        }

        /// <summary>True when the server treats this container as player-built: it vacuums into it, keeps its settings and takes crafting
        /// materials from it (the same IsPlayerBuilt test on the server). Its ParamKey.CraftSources list when sent, else the size table.</summary>
        public static bool IsServerContainer(Container container)
        {
            ReadRules();
            ZDO? zdo = RootZdo(container);
            return zdo != null && IsSource(container, zdo);
        }

        /// <summary>The server's list of source prefabs when it sent one (Wonderland 1.13.1+); before that, its container size table.</summary>
        private static bool IsSource(Container container, ZDO zdo)
        {
            return _sources != null ? _sources.Contains(zdo.GetPrefab()) : ContainerSpecs.IsListed(container);
        }

        /// <summary>A ship hull a client simulates (its ZDO is owned by a player near it, this one included): the server leaves its hold alone.</summary>
        private static bool IsSimulatedByAClient(Container container, ZDO zdo)
        {
            if (container.GetComponentInParent<Ship>() == null)
            {
                return false;
            }
            long owner = zdo.GetOwner();
            if (owner == 0L)
            {
                return false;
            }
            ZNetPeer? server = ZNet.instance != null ? ZNet.instance.GetServerPeer() : null;
            return server == null || owner != server.m_uid;
        }
    }
}
