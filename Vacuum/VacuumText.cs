#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using AliceLink;

namespace Alice.Vacuum
{
    /// <summary>The words of the "what the vacuum just did" toast, with the game's name lookups passed in so no game type is needed (tests/LinkTests runs it).</summary>
    internal static class VacuumText
    {
        /// <summary>Most chests named in one toast; the rest are counted.</summary>
        public const int MaxChests = 2;

        /// <summary>Most item types named per chest; the rest are counted.</summary>
        public const int MaxItemsPerChest = 3;

        /// <summary>
        /// "+12 Wood, +5 Stone -> Wood chest". Entries are grouped by receiving chest in order of first appearance; an entry that moved nothing is skipped.
        /// Returns "" when there is nothing to say. ASCII on purpose: the game's body font does not carry every arrow glyph.
        /// </summary>
        public static string Toast(IEnumerable<VacuumMovedEntry> entries, Func<string, string> itemName, Func<int, string> chestName)
        {
            List<int> order = new List<int>();
            Dictionary<int, List<string>> items = new Dictionary<int, List<string>>();
            foreach (VacuumMovedEntry e in entries)
            {
                if (e.Amount == 0)
                {
                    continue;
                }
                List<string>? list;
                if (!items.TryGetValue(e.ChestPrefab, out list))
                {
                    list = new List<string>();
                    items[e.ChestPrefab] = list;
                    order.Add(e.ChestPrefab);
                }
                list!.Add("+" + e.Amount + " " + itemName(e.Item));
            }
            if (order.Count == 0)
            {
                return "";
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < order.Count && i < MaxChests; i++)
            {
                if (i > 0)
                {
                    sb.Append("; ");
                }
                List<string> list = items[order[i]];
                for (int j = 0; j < list.Count && j < MaxItemsPerChest; j++)
                {
                    sb.Append(j > 0 ? ", " : "").Append(list[j]);
                }
                if (list.Count > MaxItemsPerChest)
                {
                    sb.Append(", ").Append(AliceText.L("alice_vac_more", list.Count - MaxItemsPerChest));
                }
                sb.Append(" -> ").Append(chestName(order[i]));
            }
            if (order.Count > MaxChests)
            {
                sb.Append(' ').Append(AliceText.L(order.Count - MaxChests == 1 ? "alice_vac_more_chest_one" : "alice_vac_more_chest_many", order.Count - MaxChests));
            }
            return sb.ToString();
        }
    }
}
