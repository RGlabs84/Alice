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
            string material = s.Kind == StationKind.Kiln ? "wood" : "ore";
            switch (s.Reason)
            {
                case StationReason.Fed:
                    return "fed " + Ago(s.NoteAgeSeconds) + " ago";
                case StationReason.Full:
                    return "full";
                case StationReason.NoFuelSource:
                    return "no fuel in reach";
                case StationReason.NoInputSource:
                    return "no " + material + " in reach";
                case StationReason.KilnFilter:
                    return "kiln filter: no allowed wood in reach";
                case StationReason.OwnerBusy:
                    return "waiting for its owner's game";
                case StationReason.Blocked:
                    return "blocked";
                default:
                    return "";
            }
        }

        /// <summary>What a station's second half is called: a kiln is fed wood, everything else ore.</summary>
        public static string OreWord(StationKind kind) => kind == StationKind.Kiln ? "wood" : "ore";

        /// <summary>The halves the player has taken over ("fuel by hand", "ore by hand", "wood by hand"); empty when every half the station has is automatic.</summary>
        public static string ByHand(StationStatus s)
        {
            bool fuel = StationLogic.HasFuelHalf(s.Kind) && !s.FuelOn;
            bool ore = StationLogic.HasOreHalf(s.Kind) && !s.OreOn;
            string oreWord = OreWord(s.Kind);
            if (fuel && ore)
            {
                return "fuel and " + oreWord + " by hand";
            }
            return fuel ? "fuel by hand" : ore ? oreWord + " by hand" : "";
        }

        public static string Ago(ushort seconds)
        {
            if (seconds == ushort.MaxValue)
            {
                return "never";
            }
            if (seconds < 90)
            {
                return seconds + " s";
            }
            int minutes = seconds / 60;
            return minutes < 90 ? minutes + " min" : (minutes / 60) + " h";
        }

        /// <summary>The reply status of a station request, in words. 255 is LinkClient.TimedOut ("the server never answered").</summary>
        public static string Why(Status status)
        {
            switch ((int)status)
            {
                case (int)Status.Denied:
                    return "not allowed here";
                case (int)Status.OutOfRange:
                    return "too far away";
                case (int)Status.Busy:
                    return "busy, try again";
                case (int)Status.Disabled:
                    return "this server has station controls off";
                case (int)Status.RateLimited:
                    return "slow down";
                case (int)Status.NotFound:
                    return "the server does not auto-feed this one";
                case 255:
                    return "the server did not answer";
                default:
                    return "request failed (" + status + ")";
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
