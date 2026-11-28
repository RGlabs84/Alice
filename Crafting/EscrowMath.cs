#nullable enable
using System;
using System.Collections.Generic;
using AliceLink;

namespace Alice.Crafting
{
    /// <summary>One material requirement, by shared-name token ("$item_wood"). Plain data: no game types.</summary>
    internal readonly struct Need
    {
        public readonly string Item;
        public readonly int Amount;

        public Need(string item, int amount)
        {
            Item = item;
            Amount = amount;
        }
    }

    /// <summary>
    /// The arithmetic of crafting and building from chests, kept free of game types so tests/LinkTests can run it.
    ///
    /// The model, which is the owner's "no top-up": the server holds the missing materials in ESCROW. Nothing is ever put in the
    /// player's bag. The check counts bag + escrow; when vanilla consumes materials the bag gives only ITS share
    /// (requirement minus what escrow holds), and the escrow is committed. A mistake in this arithmetic would either
    /// destroy items (committing escrow that was not needed) or create them (consuming less than the recipe costs), so every
    /// function here is exact and tested at its boundaries. Requirements may list an item twice; everything sums per item first.
    /// </summary>
    internal static class EscrowMath
    {
        public static Dictionary<string, int> Total(IEnumerable<Need> needs)
        {
            Dictionary<string, int> total = new Dictionary<string, int>();
            foreach (Need n in needs)
            {
                if (n.Amount <= 0)
                {
                    continue;
                }
                total.TryGetValue(n.Item, out int have);
                total[n.Item] = have + n.Amount;
            }
            return total;
        }

        private static int Held(IDictionary<string, int>? held, string item)
        {
            return held != null && held.TryGetValue(item, out int n) ? n : 0;
        }

        /// <summary>What the bag lacks, per item: the amounts to ask the server for.</summary>
        public static List<Need> Shortfall(IEnumerable<Need> required, Func<string, int> bag)
        {
            List<Need> lack = new List<Need>();
            foreach (KeyValuePair<string, int> r in Total(required))
            {
                int missing = r.Value - bag(r.Key);
                if (missing > 0)
                {
                    lack.Add(new Need(r.Key, missing));
                }
            }
            return lack;
        }

        /// <summary>True when bag + escrow cover every requirement (the answer vanilla's check should get while a reservation is held).</summary>
        public static bool Covers(IEnumerable<Need> required, IDictionary<string, int>? held, Func<string, int> bag)
        {
            foreach (KeyValuePair<string, int> r in Total(required))
            {
                if (bag(r.Key) + Held(held, r.Key) < r.Value)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// What the bag must give when escrow covers the rest: per item, requirement minus min(escrow, requirement). False when the bag
        /// cannot give that, or when escrow holds something the requirement does not use (committing it would destroy that surplus).
        /// With no escrow this is simply the whole requirement.
        /// </summary>
        public static bool BagShare(IEnumerable<Need> required, IDictionary<string, int>? held, Func<string, int> bag, out List<Need> fromBag)
        {
            fromBag = new List<Need>();
            Dictionary<string, int> total = Total(required);
            if (held != null)
            {
                foreach (KeyValuePair<string, int> h in held)
                {
                    if (h.Value > 0 && (!total.TryGetValue(h.Key, out int wanted) || h.Value > wanted))
                    {
                        return false; // escrow holds more than the requirement can use: do not commit it
                    }
                }
            }
            foreach (KeyValuePair<string, int> r in total)
            {
                int share = r.Value - Math.Min(Held(held, r.Key), r.Value);
                if (share <= 0)
                {
                    continue;
                }
                if (bag(r.Key) < share)
                {
                    return false;
                }
                fromBag.Add(new Need(r.Key, share));
            }
            return true;
        }

        /// <summary>
        /// The next placement's shortfall, sized for the bag AFTER the current placement has taken its share. Reserving it from the
        /// bag as it is now would hold too little: the bag is about to give up part of what it counts today.
        /// </summary>
        public static List<Need> NextShortfall(IEnumerable<Need> required, IDictionary<string, int>? currentHeld, Func<string, int> bag)
        {
            List<Need> lack = new List<Need>();
            foreach (KeyValuePair<string, int> r in Total(required))
            {
                int share = r.Value - Math.Min(Held(currentHeld, r.Key), r.Value);
                int bagAfter = Math.Max(0, bag(r.Key) - share);
                int missing = r.Value - bagAfter;
                if (missing > 0)
                {
                    lack.Add(new Need(r.Key, missing));
                }
            }
            return lack;
        }

        // ---- batches (AAA_Crafting's "craft N" calls the game's craft step N times in one frame) ------------------------------------

        /// <summary>A batch's whole requirement: one unit's requirement, <paramref name="units"/> times over, summed per item.</summary>
        public static List<Need> Times(IEnumerable<Need> unit, int units)
        {
            List<Need> all = new List<Need>();
            foreach (KeyValuePair<string, int> r in Total(unit))
            {
                all.Add(new Need(r.Key, checked(r.Value * Math.Max(1, units))));
            }
            return all;
        }

        /// <summary>
        /// One unit of a batch, ESCROW FIRST: per item, min(what the reservation still holds, the unit's need) comes from the escrow and the rest from
        /// the bag. Escrow first means the reservation is used up in the batch's earliest units and can be committed the moment it is, so a later
        /// unit that the game refuses (a full bag, say) leaves nothing reserved behind. Summed over a whole batch that the reservation was sized for
        /// (shortfall of the whole batch), the escrow parts equal exactly what was reserved and the bag parts exactly what the bag held of it.
        /// </summary>
        public static void UnitSplit(IEnumerable<Need> unit, IDictionary<string, int> remaining, out List<Need> fromEscrow, out List<Need> fromBag)
        {
            fromEscrow = new List<Need>();
            fromBag = new List<Need>();
            foreach (KeyValuePair<string, int> r in Total(unit))
            {
                int escrow = Math.Min(Math.Max(0, Held(remaining, r.Key)), r.Value);
                if (escrow > 0)
                {
                    fromEscrow.Add(new Need(r.Key, escrow));
                }
                if (r.Value - escrow > 0)
                {
                    fromBag.Add(new Need(r.Key, r.Value - escrow));
                }
            }
        }

        /// <summary>True when the reservation has nothing left: every item it held has been used by the batch's units.</summary>
        public static bool Exhausted(IDictionary<string, int> remaining)
        {
            foreach (KeyValuePair<string, int> r in remaining)
            {
                if (r.Value > 0)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>The server's echo of what it took must equal what was asked for, item by item, exactly.</summary>
        public static bool TakenMatches(IEnumerable<CraftNeed> taken, IEnumerable<Need> asked)
        {
            Dictionary<string, int> want = Total(asked);
            Dictionary<string, int> got = new Dictionary<string, int>();
            foreach (CraftNeed n in taken)
            {
                got.TryGetValue(n.Item, out int sum);
                got[n.Item] = sum + n.Amount;
            }
            if (want.Count != got.Count)
            {
                return false;
            }
            foreach (KeyValuePair<string, int> w in want)
            {
                if (!got.TryGetValue(w.Key, out int amount) || amount != w.Value)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
