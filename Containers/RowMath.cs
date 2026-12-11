using System.Collections.Generic;

namespace Alice.Containers
{
    /// <summary>Closing the empty rows of a chest, and how much taller its window gets. No game types: the plain-.NET tests run it.</summary>
    internal static class RowMath
    {
        /// <summary>
        /// The new row of every old row once empty rows between occupied ones are closed up, or null when there is nothing to close.
        /// Rows keep their order and their contents, so no two stacks can meet and columns never change.
        /// </summary>
        internal static Dictionary<int, int>? CloseGaps(IEnumerable<int> occupiedRows)
        {
            SortedSet<int> rows = new SortedSet<int>(occupiedRows);
            Dictionary<int, int> map = new Dictionary<int, int>();
            bool moves = false;
            foreach (int row in rows)
            {
                if (row < 0)
                {
                    return null; // not a grid position: leave the chest alone
                }
                int to = map.Count;
                moves |= to != row;
                map[row] = to;
            }
            return moves ? map : null;
        }

        /// <summary>How much taller the window becomes: what the rows need beyond what shows now, never more than the room under it.</summary>
        internal static float Extra(int rows, float rowHeight, float visible, float roomBelow)
        {
            float extra = System.Math.Min(rows * rowHeight - visible, roomBelow);
            return extra >= rowHeight * 0.25f ? extra : 0f;
        }
    }

    /// <summary>The bag's row count (Feature.BagRows). Only ever grows: a smaller bag makes the game drop what no longer fits.</summary>
    internal static class BagMath
    {
        internal const int Vanilla = 4;

        /// <summary>Player.SetInventorySize clamps to this.</summary>
        internal const int Max = 9;

        /// <summary>
        /// The row count to set, or 0 for "leave the bag alone". No stored count is the game's own 4 (Server Characters clears a new character's keys after
        /// the game wrote it); one that cannot be read is left alone.
        /// </summary>
        internal static int Target(string? stored, int wanted)
        {
            if (wanted <= Vanilla || !int.TryParse(stored ?? "4", out int have) || have >= wanted)
            {
                return 0;
            }
            int target = System.Math.Min(wanted, Max);
            return target > have ? target : 0;
        }
    }
}
