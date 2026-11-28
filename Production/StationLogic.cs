#nullable enable
using AliceLink;

namespace Alice.Production
{
    /// <summary>
    /// The decisions about stations that involve no game object, so tests/LinkTests can run them on plain .NET.
    /// What a key press MEANS for each state a station can be in is the subtle part of the production feature.
    /// </summary>
    internal static class StationLogic
    {
        /// <summary>A kiln takes only wood (its "ore"): it has no fuel to feed, whatever its FuelOn bit says (found live: the server never feeds fuel to a station without a fuel item).</summary>
        public static bool HasFuelHalf(StationKind kind) => kind != StationKind.Kiln;

        /// <summary>A fire takes only fuel.</summary>
        public static bool HasOreHalf(StationKind kind) => kind != StationKind.Fireplace;

        /// <summary>
        /// Whether the server is really feeding this station anything: switched on, and at least one half it HAS still on. A fire has only
        /// fuel, so a fire with its fuel off is simply off; a kiln has only wood, so a kiln with its wood off is off; a smelter with both
        /// halves off is off however its main switch reads.
        /// </summary>
        public static bool EffectivelyOn(StationStatus s)
        {
            return s.Enabled && ((HasFuelHalf(s.Kind) && s.FuelOn) || (HasOreHalf(s.Kind) && s.OreOn));
        }

        /// <summary>
        /// Turns a key press into a request. With a status on screen the press means "make it the opposite of what I am looking at",
        /// sent as an absolute SET - idempotent, so two players pressing at once, or a hover that is a few seconds stale, still end
        /// where the pressers meant (a flip would send the second one back). Only when no status has been seen yet does it ask for a flip.
        /// Switching a half ON also switches the station on, and re-enabling a station keeps the fuel/ore choices the player made,
        /// unless that would leave it with nothing to feed. <paramref name="key"/> is Enabled, FuelOn or OreOn.
        /// </summary>
        public static SetStationPrefsReq Decide(ZdoRef id, StationFlags key, StationStatus? seen)
        {
            if (seen == null)
            {
                return new SetStationPrefsReq { Id = id, Mask = key, Toggle = true };
            }

            SetStationPrefsReq request = new SetStationPrefsReq { Id = id, Toggle = false };
            switch (key)
            {
                case StationFlags.Enabled:
                    if (EffectivelyOn(seen))
                    {
                        request.Mask = StationFlags.Enabled;
                        request.Values = StationFlags.None;
                    }
                    else
                    {
                        bool halfLeft = (HasFuelHalf(seen.Kind) && seen.FuelOn) || (HasOreHalf(seen.Kind) && seen.OreOn);
                        request.Mask = halfLeft ? StationFlags.Enabled : StationFlags.All;
                        request.Values = request.Mask;
                    }
                    break;
                case StationFlags.FuelOn:
                    SetHalf(request, StationFlags.FuelOn, seen.Enabled && seen.FuelOn);
                    break;
                default:
                    SetHalf(request, StationFlags.OreOn, seen.Enabled && seen.OreOn);
                    break;
            }
            return request;
        }

        private static void SetHalf(SetStationPrefsReq request, StationFlags half, bool currentlyOn)
        {
            if (currentlyOn)
            {
                request.Mask = half;
                request.Values = StationFlags.None;
            }
            else
            {
                request.Mask = half | StationFlags.Enabled;
                request.Values = half | StationFlags.Enabled;
            }
        }
    }
}
