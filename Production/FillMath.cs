#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Alice.Crafting;

namespace Alice.Production
{
    /// <summary>
    /// The arithmetic of Shift+E "fill this station" (StationFill), with no game types so tests/LinkTests can run it on plain .NET.
    ///
    /// ZERO ITEM LOSS is decided here. The station gets its units through the game's own RPCs (RPC_AddOre / RPC_AddFuel), which carry
    /// no item: the bag and the chest reservation are only debited AFTER the station's own data shows the units arrived, and never for
    /// more units than arrived (Settle). A unit that never arrives is never paid for; a unit that arrived but could not be counted
    /// (the station burned or smelted one while Alice was watching) is paid for by nobody - a duplicate, the lesser fault.
    /// </summary>
    internal static class FillMath
    {
        /// <summary>No station holds more than this; a guard against a mod-made station with an absurd cap.</summary>
        public const int MaxUnits = 1000;

        /// <summary>The longest list of lines a chest reservation may carry (CraftNeed.MaxLines on the wire).</summary>
        public const int MaxChestLines = 32;

        // ---- how many units fit ------------------------------------------------------------------------------------

        /// <summary>A smelter's (kiln's, windmill's...) input queue: Smelter.OnAddOre refuses once the queue holds m_maxOre.</summary>
        public static int OreRoom(int queued, int maxOre)
        {
            if (maxOre <= 0)
            {
                return 0;
            }
            return Math.Max(0, Math.Min(MaxUnits, maxOre - Math.Max(0, queued)));
        }

        /// <summary>A smelter's fuel: Smelter.OnAddFuel refuses while fuel &gt; m_maxFuel - 1, and RPC_AddFuel adds a whole 1 with no cap.</summary>
        public static int SmelterFuelRoom(float fuel, int maxFuel)
        {
            if (maxFuel <= 0 || float.IsNaN(fuel) || float.IsInfinity(fuel))
            {
                return 0;
            }
            int n = 0;
            float f = fuel;
            while (n < MaxUnits && !(f > maxFuel - 1))
            {
                f += 1f;
                n++;
            }
            return n;
        }

        /// <summary>
        /// A fire's fuel, exactly as Fireplace.Interact and Fireplace.RPC_AddFuel decide it: refused while CeilToInt(fuel) &gt;= m_maxFuel,
        /// otherwise clamp to [0, max], add 1, clamp again. Every unit counted here therefore lands whole (the owner re-checks the cap
        /// and silently drops a unit that does not fit, so Alice never sends more than this).
        /// </summary>
        public static int FireplaceFuelRoom(float fuel, float maxFuel)
        {
            if (!(maxFuel > 0f) || float.IsNaN(fuel) || float.IsInfinity(fuel) || float.IsInfinity(maxFuel))
            {
                return 0;
            }
            int n = 0;
            float f = fuel;
            while (n < MaxUnits && !((float)Math.Ceiling(f) >= maxFuel))
            {
                f = Clamp(Clamp(f, 0f, maxFuel) + 1f, 0f, maxFuel);
                n++;
            }
            return n;
        }

        // ---- what to use ---------------------------------------------------------------------------------------------

        /// <summary>
        /// The station's accepted items in the order a fill uses them: what it is already working through first (so a copper smelter
        /// stays a copper smelter), then the station's own list. Each item once; anything the station does not accept is dropped.
        /// </summary>
        public static List<string> Order(IEnumerable<string> queued, IReadOnlyList<string> accepted)
        {
            List<string> order = new List<string>();
            HashSet<string> known = new HashSet<string>();
            foreach (string item in accepted)
            {
                if (!string.IsNullOrEmpty(item))
                {
                    known.Add(item);
                }
            }
            foreach (string item in queued)
            {
                if (item != null && known.Contains(item) && !order.Contains(item))
                {
                    order.Add(item);
                }
            }
            foreach (string item in accepted)
            {
                if (!string.IsNullOrEmpty(item) && !order.Contains(item))
                {
                    order.Add(item);
                }
            }
            return order;
        }

        internal sealed class Plan
        {
            /// <summary>Units the server is asked to take out of the chests (one reservation, all or nothing).</summary>
            public readonly List<Need> FromChests = new List<Need>();

            /// <summary>Units taken from the bag, in the order they are sent.</summary>
            public readonly List<Need> FromBag = new List<Need>();

            public int Chests => Sum(FromChests);

            public int Bag => Sum(FromBag);

            public int Total => Chests + Bag;
        }

        /// <summary>
        /// Bag first, then the chests, item by item in <paramref name="order"/>, until <paramref name="room"/> units are planned.
        /// The chest counts are ADVISORY (ChestStock); the server's reservation is the authority and is all-or-nothing.
        /// </summary>
        public static Plan Make(int room, IReadOnlyList<string> order, Func<string, int> inBag, Func<string, int> inChests)
        {
            Plan plan = new Plan();
            int left = Math.Max(0, Math.Min(MaxUnits, room));
            foreach (string item in order)
            {
                if (left <= 0)
                {
                    break;
                }
                int n = Math.Min(left, Math.Max(0, inBag(item)));
                if (n > 0)
                {
                    plan.FromBag.Add(new Need(item, n));
                    left -= n;
                }
            }
            foreach (string item in order)
            {
                if (left <= 0 || plan.FromChests.Count >= MaxChestLines)
                {
                    break;
                }
                int n = Math.Min(left, Math.Min(ushort.MaxValue, Math.Max(0, inChests(item))));
                if (n > 0)
                {
                    plan.FromChests.Add(new Need(item, n));
                    left -= n;
                }
            }
            return plan;
        }

        /// <summary>
        /// What is actually sent, given the room the station has at the moment of sending (it may have changed while the server reserved).
        /// The reserved chest units go whole or not at all - a reservation is settled as one - and the bag fills what is left, in order.
        /// </summary>
        public static bool Fit(Plan plan, int roomNow, out List<Need> bagToSend)
        {
            int room = Math.Max(0, roomNow);
            bool chests = plan.Chests > 0 && plan.Chests <= room;
            int bagUnits = Math.Min(plan.Bag, room - (chests ? plan.Chests : 0));
            bagToSend = FirstUnits(plan.FromBag, bagUnits);
            return chests;
        }

        /// <summary>The first <paramref name="units"/> units of a list, in order.</summary>
        public static List<Need> FirstUnits(IReadOnlyList<Need> list, int units)
        {
            List<Need> prefix = new List<Need>();
            int left = Math.Max(0, units);
            foreach (Need need in list)
            {
                if (left <= 0)
                {
                    break;
                }
                int n = Math.Min(left, need.Amount);
                if (n > 0)
                {
                    prefix.Add(new Need(need.Item, n));
                    left -= n;
                }
            }
            return prefix;
        }

        // ---- did it land, and who pays ---------------------------------------------------------------------------------

        /// <summary>Units that arrived in a smelter's queue, as its data shows them.</summary>
        public static int LandedOre(int before, int now) => now - before;

        /// <summary>
        /// Units that arrived as fuel. Whole units are added and a fire burns a tiny fraction in the few seconds Alice watches, so the
        /// change is rounded to the nearest unit: burning can never round a missing unit into an arrived one.
        /// </summary>
        public static int LandedFuel(float before, float now)
        {
            float delta = now - before;
            if (float.IsNaN(delta) || float.IsInfinity(delta))
            {
                return 0;
            }
            return (int)Math.Floor(delta + 0.5f);
        }

        /// <summary>
        /// Who pays for what arrived. The chest units are SENT FIRST, so when only part of a fill arrives (the owner's game went away
        /// part-way: everything after that point is dropped) the arrived units are the chest units and then the first bag units.
        /// The reservation is committed only if all of its units arrived; the bag gives up only units that arrived after them.
        /// Total debited &lt;= units that arrived, always.
        /// </summary>
        public static void Settle(int sentChests, int sentBag, int landed, out bool commitChests, out int removeFromBag)
        {
            sentChests = Math.Max(0, sentChests);
            sentBag = Math.Max(0, sentBag);
            int arrived = Math.Max(0, Math.Min(landed, sentChests + sentBag));
            commitChests = sentChests > 0 && arrived >= sentChests;
            removeFromBag = Math.Max(0, Math.Min(sentBag, arrived - sentChests));
        }

        /// <summary>
        /// Whether a station owned by another player is being ticked by that player's game right now (their Smelter / Fireplace writes
        /// a time stamp into the station's data every tick, under IsOwner). A station whose owner stopped ticking (a portal jump, a crash)
        /// would drop what Alice sends, so the fill is not started.
        /// </summary>
        public static bool OwnerTicking(long stampTicks, long nowTicks, double maxAgeSeconds)
        {
            if (stampTicks <= 0L)
            {
                return false;
            }
            double age = (nowTicks - stampTicks) / (double)TimeSpan.TicksPerSecond;
            return age >= -5.0 && age <= maxAgeSeconds; // a little clock skew between two machines is fine
        }

        // ---- words -----------------------------------------------------------------------------------------------------

        /// <summary>"Smelter: +10 Copper ore (4 from your bag, 6 from chests)", "Smelter: +3 Copper ore, +2 Tin ore (from your bag)".</summary>
        public static string Added(string station, IReadOnlyList<(string name, int count)> items, int fromBag, int fromChests, bool full)
        {
            StringBuilder sb = new StringBuilder(station).Append(": ");
            bool first = true;
            foreach ((string name, int count) in items)
            {
                if (count <= 0)
                {
                    continue;
                }
                if (!first)
                {
                    sb.Append(", ");
                }
                sb.Append('+').Append(count).Append(' ').Append(name);
                first = false;
            }
            if (first)
            {
                sb.Append(AliceText.L("alice_fill_nothing_added"));
                return sb.ToString();
            }
            if (fromBag > 0 && fromChests > 0)
            {
                sb.Append(' ').Append(AliceText.L("alice_fill_split", fromBag, fromChests));
            }
            else if (fromChests > 0)
            {
                sb.Append(' ').Append(AliceText.L("alice_fill_from_chests"));
            }
            else
            {
                sb.Append(' ').Append(AliceText.L("alice_fill_from_bag"));
            }
            if (full)
            {
                sb.Append(' ').Append(AliceText.L("alice_fill_full_suffix"));
            }
            return sb.ToString();
        }

        private static int Sum(List<Need> list)
        {
            int total = 0;
            foreach (Need need in list)
            {
                total += need.Amount;
            }
            return total;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
