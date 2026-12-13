#nullable enable
using System.Collections.Generic;
using AliceLink;

namespace Alice.Production
{
    /// <summary>
    /// The words Alice uses for a station's state, with no game types so tests/LinkTests runs them. One place for the hover line and the production panel,
    /// so the two never describe the same station differently.
    /// </summary>
    internal static class StationText
    {
        public enum Health
        {
            /// <summary>The server is not feeding it (switched off, or both halves off).</summary>
            Off,

            /// <summary>On, and the server's last visit did nothing worrying.</summary>
            Running,

            /// <summary>On, but the server could not find what it needs within reach - the player has something to do.</summary>
            NeedsAttention,
        }

        public static Health HealthOf(StationStatus s)
        {
            if (!StationLogic.EffectivelyOn(s))
            {
                return Health.Off;
            }
            switch (s.Reason)
            {
                case StationReason.NoFuelSource:
                case StationReason.NoInputSource:
                case StationReason.KilnFilter:
                    return Health.NeedsAttention;
                default:
                    return Health.Running;
            }
        }

        /// <summary>What the server's last visit found, in words ("fed 4 s ago"); empty when there is nothing to say.</summary>
        public static string Reason(StationStatus s)
        {
            switch (s.Reason)
            {
                case StationReason.Fed:
                    return AliceText.L("alice_st_fed_ago", Ago(s.NoteAgeSeconds));
                case StationReason.Full:
                    return AliceText.L("alice_st_full");
                case StationReason.NoFuelSource:
                    return AliceText.L("alice_st_no_fuel");
                case StationReason.NoInputSource:
                    return AliceText.L(s.Kind == StationKind.Kiln ? "alice_st_no_wood" : "alice_st_no_ore");
                case StationReason.KilnFilter:
                    return AliceText.L("alice_st_kiln_filter");
                case StationReason.OwnerBusy:
                    return AliceText.L("alice_st_waiting_owner");
                case StationReason.Blocked:
                    return AliceText.L("alice_st_blocked");
                default:
                    return "";
            }
        }

        /// <summary>What a station's second half is called: a kiln is fed wood, everything else ore.</summary>
        public static string OreWord(StationKind kind) => AliceText.L(kind == StationKind.Kiln ? "alice_st_wood" : "alice_st_ore");

        /// <summary>The halves the player has taken over ("fuel by hand", "ore by hand", "wood by hand"); empty when every half the station has is automatic.</summary>
        public static string ByHand(StationStatus s)
        {
            bool fuel = StationLogic.HasFuelHalf(s.Kind) && !s.FuelOn;
            bool ore = StationLogic.HasOreHalf(s.Kind) && !s.OreOn;
            string oreWord = OreWord(s.Kind);
            if (fuel && ore)
            {
                return AliceText.L("alice_st_both_by_hand", oreWord);
            }
            return fuel ? AliceText.L("alice_st_fuel_by_hand") : ore ? AliceText.L("alice_st_ore_by_hand", oreWord) : "";
        }

        public static string Ago(ushort seconds)
        {
            if (seconds == ushort.MaxValue)
            {
                return AliceText.L("alice_st_never");
            }
            if (seconds < 90)
            {
                return AliceText.L("alice_st_seconds", seconds);
            }
            int minutes = seconds / 60;
            return minutes < 90 ? AliceText.L("alice_st_minutes", minutes) : AliceText.L("alice_st_hours", minutes / 60);
        }

        /// <summary>The reply status of a station request, in words. 255 is LinkClient.TimedOut ("the server never answered").</summary>
        public static string Why(Status status)
        {
            switch ((int)status)
            {
                case (int)Status.Denied:
                    return AliceText.L("alice_st_denied");
                case (int)Status.OutOfRange:
                    return AliceText.L("alice_st_too_far");
                case (int)Status.Busy:
                    return AliceText.L("alice_st_busy");
                case (int)Status.Disabled:
                    return AliceText.L("alice_st_disabled");
                case (int)Status.RateLimited:
                    return AliceText.L("alice_st_slow");
                case (int)Status.NotFound:
                    return AliceText.L("alice_st_not_fed");
                case 255:
                    return AliceText.L("alice_st_no_answer");
                default:
                    return AliceText.L("alice_st_failed", status);
            }
        }

        public static void Count(IEnumerable<StationStatus> stations, out int total, out int running, out int off, out int attention)
        {
            total = running = off = attention = 0;
            foreach (StationStatus s in stations)
            {
                total++;
                switch (HealthOf(s))
                {
                    case Health.Off:
                        off++;
                        break;
                    case Health.NeedsAttention:
                        attention++;
                        break;
                    default:
                        running++;
                        break;
                }
            }
        }
    }
}
