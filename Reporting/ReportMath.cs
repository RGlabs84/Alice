#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using AliceLink;

namespace Alice.Reporting
{
    /// <summary>
    /// The arithmetic of player-reported statistics (docs/R2-REPORTED-STATS-WIRE.md), free of game types so tests/LinkTests runs it. The game keeps these counters
    /// per CHARACTER across ALL worlds, so only deltas since a baseline are ever sent. A counter is never reset by Alice and never goes backwards by Alice's doing;
    /// if it does (a character file swapped mid-session) the baseline simply follows it down and nothing is reported for that window.
    /// </summary>
    internal sealed class StatTracker
    {
        /// <summary>The server rejects a delta above this (BadRequest). A real window never gets near it; a jump larger than this is sent over several reports.</summary>
        public const long MaxDelta = 1000000;

        private static readonly ReportedStat[] Order =
        {
            ReportedStat.Crafts, ReportedStat.Builds, ReportedStat.Trees, ReportedStat.BossLastHits, ReportedStat.Kills, ReportedStat.BossKills,
        };

        private readonly Dictionary<ReportedStat, long> _baseline = new Dictionary<ReportedStat, long>();

        public static IReadOnlyList<ReportedStat> Tracked => Order;

        /// <summary>Takes <paramref name="current"/> as the starting point: everything that happens from now on is a delta.</summary>
        public void Reset(IDictionary<ReportedStat, long> current)
        {
            _baseline.Clear();
            foreach (ReportedStat stat in Order)
            {
                _baseline[stat] = current.TryGetValue(stat, out long v) ? v : 0;
            }
        }

        public bool HasBaseline => _baseline.Count > 0;

        /// <summary>What rose since the baseline, in a fixed order, each delta at most <see cref="MaxDelta"/>. A counter below its baseline rebaselines silently.</summary>
        public List<ReportedStatDelta> Pending(IDictionary<ReportedStat, long> current)
        {
            List<ReportedStatDelta> list = new List<ReportedStatDelta>();
            foreach (ReportedStat stat in Order)
            {
                long now = current.TryGetValue(stat, out long v) ? v : 0;
                if (!_baseline.TryGetValue(stat, out long was))
                {
                    _baseline[stat] = now; // never seen: start here, report nothing for it
                    continue;
                }
                if (now < was)
                {
                    _baseline[stat] = now;
                    continue;
                }
                long delta = Math.Min(now - was, MaxDelta);
                if (delta > 0)
                {
                    list.Add(new ReportedStatDelta { Stat = stat, Delta = (uint)delta });
                }
            }
            return list;
        }

        /// <summary>The server took these deltas: move the baseline up by exactly what was sent (not to the current value, so what happened since stays pending).</summary>
        public void Acknowledge(IEnumerable<ReportedStatDelta> sent)
        {
            foreach (ReportedStatDelta d in sent)
            {
                _baseline.TryGetValue(d.Stat, out long was);
                _baseline[d.Stat] = was + d.Delta;
            }
        }
    }

    /// <summary>A player's best skill and the sum of all skill levels, as reported (levels floored).</summary>
    internal readonly struct SkillSummary : IEquatable<SkillSummary>
    {
        public readonly string Top;
        public readonly ushort TopLevel;
        public readonly ushort Sum;

        public SkillSummary(string top, ushort topLevel, ushort sum)
        {
            Top = top;
            TopLevel = topLevel;
            Sum = sum;
        }

        public bool Equals(SkillSummary other) => Top == other.Top && TopLevel == other.TopLevel && Sum == other.Sum;

        public override bool Equals(object? obj) => obj is SkillSummary other && Equals(other);

        public override int GetHashCode() => (Top.GetHashCode() * 397) ^ (TopLevel << 16) ^ Sum;
    }

    internal static class SkillText
    {
        /// <summary>"WoodCutting" -> "Wood Cutting": the game's skill enum names, spaced the way a person writes them.</summary>
        public static string Humanize(string enumName)
        {
            StringBuilder sb = new StringBuilder(enumName.Length + 4);
            for (int i = 0; i < enumName.Length; i++)
            {
                char c = enumName[i];
                if (i > 0 && char.IsUpper(c) && char.IsLower(enumName[i - 1]))
                {
                    sb.Append(' ');
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Only letters, spaces, apostrophes and hyphens survive (what the server accepts; anything else would be exported as null), at most 32 bytes, no leading or
        /// trailing space. A mod's skill with odd characters loses just those characters.
        /// </summary>
        public static string Sanitize(string name)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == ' ' || c == '\'' || c == '-')
                {
                    if (sb.Length < ReportStatsReq.MaxSkillBytes)
                    {
                        sb.Append(c);
                    }
                }
            }
            return sb.ToString().Trim();
        }

        /// <summary>The highest skill (the first one on a tie) and the floor-sum of every level. Levels are floored and clamped to 0-100 for the top skill; a top skill below level 1 is no skill at all.</summary>
        public static SkillSummary Summarise(IEnumerable<KeyValuePair<string, float>> skills)
        {
            string top = "";
            int topLevel = 0;
            long sum = 0;
            foreach (KeyValuePair<string, float> skill in skills)
            {
                float raw = float.IsNaN(skill.Value) ? 0f : skill.Value;
                int level = (int)Math.Max(0f, Math.Min(100f, (float)Math.Floor(raw)));
                sum += level;
                if (level > topLevel)
                {
                    topLevel = level;
                    top = Sanitize(Humanize(skill.Key));
                }
            }
            return new SkillSummary(top, (ushort)topLevel, (ushort)Math.Min(sum, ushort.MaxValue));
        }
    }

    /// <summary>The player's standing answer about sharing.</summary>
    internal enum ShareMode
    {
        /// <summary>Ask once per server (the default). Nothing is sent before a yes.</summary>
        Ask,

        /// <summary>Share with every server that offers it, unless the player said no to that server.</summary>
        Always,

        /// <summary>Never share. Alice only still talks to a server it has reported to before, to ask it to forget the player.</summary>
        Never,
    }

    internal enum ConsentAnswer
    {
        Unknown,
        Yes,
        No,
    }

    /// <summary>
    /// The per-server answers, kept in Alice's own config as plain text the player can read and edit ("address=yes;address=no"), and the list of servers Alice has
    /// reported to (so a later "no" can ask exactly those servers to forget). Pure string handling; bounded so it can never grow without limit.
    /// </summary>
    internal static class ConsentBook
    {
        public const int MaxEntries = 64;

        /// <summary>A server key safe to store: the separators of the format are replaced.</summary>
        public static string Clean(string server)
        {
            string s = (server ?? "").Trim().Replace(';', '_').Replace('=', '_').Replace(',', '_');
            return s.Length == 0 ? "unknown" : s;
        }

        public static ConsentAnswer Get(string stored, string server)
        {
            string key = Clean(server);
            foreach (string entry in (stored ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = entry.LastIndexOf('=');
                if (eq <= 0 || entry.Substring(0, eq).Trim() != key)
                {
                    continue;
                }
                string value = entry.Substring(eq + 1).Trim().ToLowerInvariant();
                return value == "yes" ? ConsentAnswer.Yes : value == "no" ? ConsentAnswer.No : ConsentAnswer.Unknown;
            }
            return ConsentAnswer.Unknown;
        }

        /// <summary>The stored text with this server's answer replaced (or removed, for Unknown). The newest entries are kept when there are too many.</summary>
        public static string Set(string stored, string server, ConsentAnswer answer)
        {
            string key = Clean(server);
            List<string> entries = new List<string>();
            foreach (string entry in (stored ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = entry.LastIndexOf('=');
                if (eq > 0 && entry.Substring(0, eq).Trim() == key)
                {
                    continue;
                }
                if (eq > 0)
                {
                    entries.Add(entry.Trim());
                }
            }
            if (answer != ConsentAnswer.Unknown)
            {
                entries.Add(key + "=" + (answer == ConsentAnswer.Yes ? "yes" : "no"));
            }
            while (entries.Count > MaxEntries)
            {
                entries.RemoveAt(0);
            }
            return string.Join(";", entries);
        }

        public static bool Contains(string list, string server)
        {
            string key = Clean(server);
            foreach (string entry in (list ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Trim() == key)
                {
                    return true;
                }
            }
            return false;
        }

        public static string Add(string list, string server)
        {
            if (Contains(list, server))
            {
                return list;
            }
            List<string> entries = new List<string>((list ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            entries.Add(Clean(server));
            while (entries.Count > MaxEntries)
            {
                entries.RemoveAt(0);
            }
            return string.Join(";", entries);
        }

        public static string Remove(string list, string server)
        {
            string key = Clean(server);
            List<string> entries = new List<string>();
            foreach (string entry in (list ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Trim() != key)
                {
                    entries.Add(entry.Trim());
                }
            }
            return string.Join(";", entries);
        }

        /// <summary>What Alice does for this server: an explicit "no" for the server always wins, then the standing mode, then the server's own answer.</summary>
        public static ConsentAnswer Effective(ShareMode mode, ConsentAnswer perServer)
        {
            if (mode == ShareMode.Never || perServer == ConsentAnswer.No)
            {
                return ConsentAnswer.No;
            }
            if (perServer == ConsentAnswer.Yes || mode == ShareMode.Always)
            {
                return ConsentAnswer.Yes;
            }
            return ConsentAnswer.Unknown;
        }
    }
}
