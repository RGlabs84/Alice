#nullable enable
using System;
using System.Collections.Generic;

namespace AliceLink
{
    /// <summary>
    /// The beehive rules both mods share (Feature.BeesAnywhere), with no game type in them so the plain-.NET tests run them.
    ///
    /// The biome mask uses the game's own Heightmap.Biome bits. <see cref="AllBiomes"/> is every bit, so it also covers a
    /// biome another mod adds (Expand World Data numbers its own from 1024).
    /// </summary>
    public static class HiveRules
    {
        public const int AllBiomes = -1;

        /// <summary>Only a hive that makes this item counts: the game's bird nest (piece_birdnest) is a Beehive component too.</summary>
        public const string HoneyPrefab = "Honey";

        private static readonly Dictionary<string, int> Names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "Meadows", 1 }, { "Swamp", 2 }, { "Mountain", 4 }, { "BlackForest", 8 }, { "Plains", 16 },
            { "AshLands", 32 }, { "DeepNorth", 64 }, { "Ocean", 256 }, { "Mistlands", 512 },
        };

        /// <summary>
        /// "All", or a comma-separated list of biome names; a plain number is taken as biome bits (for a modded biome).
        /// A word that is neither goes to <paramref name="unknown"/> and unlocks nothing.
        /// </summary>
        public static int ParseBiomes(string? list, List<string>? unknown = null)
        {
            int mask = 0;
            foreach (string part in (list ?? "").Split(','))
            {
                string name = part.Trim();
                if (name.Length == 0)
                {
                    continue;
                }
                if (string.Equals(name, "All", StringComparison.OrdinalIgnoreCase))
                {
                    mask = AllBiomes;
                }
                else if (Names.TryGetValue(name, out int bit))
                {
                    mask |= bit;
                }
                else if (int.TryParse(name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) && number > 0)
                {
                    mask |= number;
                }
                else
                {
                    unknown?.Add(name);
                }
            }
            return mask;
        }

        /// <summary>The ground is known (not 0 = None) and the mask lists it.</summary>
        public static bool Allows(int mask, int biome) => biome != 0 && (mask & biome) != 0;

        /// <summary>What the server should write to a hive nobody's game is running. Write = false: leave it alone.</summary>
        public struct Credit
        {
            public bool Write;
            public int Level;

            /// <summary>The hive's new clock: this many seconds before now (the part of a honey already made).</summary>
            public double ClockBack;
        }

        /// <summary>
        /// Beehive.UpdateBees' arithmetic on the hive's own stored clock. A game that IS running the hive moves that clock every
        /// 10 s, so a clock younger than <paramref name="minIdle"/> means hands off: that is what makes counting the same time
        /// twice impossible, whoever runs the hive. A full hive's clock moves on too, so emptying it does not refill it at once.
        /// </summary>
        public static Credit Tick(double idleSeconds, float product, int level, int maxHoney, float secondsPerHoney, double minIdle)
        {
            Credit none = new Credit { Level = level };
            if (secondsPerHoney <= 0f || maxHoney <= 0 || double.IsNaN(idleSeconds) || idleSeconds < minIdle)
            {
                return none;
            }
            double total = idleSeconds + (product > 0f && !float.IsInfinity(product) ? product : 0f);
            if (total < secondsPerHoney)
            {
                return none;
            }
            double units = Math.Floor(total / secondsPerHoney);
            int have = Math.Max(0, level);
            bool full = have + units >= maxHoney;
            return new Credit
            {
                Write = true,
                Level = full ? Math.Max(have, maxHoney) : have + (int)units,
                ClockBack = full ? 0.0 : total - units * secondsPerHoney,
            };
        }
    }
}
