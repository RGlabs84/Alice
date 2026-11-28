using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using UnityEngine;

namespace Alice.Production
{
    /// <summary>
    /// What the server last told us about each station we have looked at. The hover text is built every frame,
    /// so it reads this cache and never the network: a refresh is asked for at most once per RetrySeconds per
    /// station, and only while the player is actually looking at it.
    /// </summary>
    internal static class StationCache
    {
        private const float FreshSeconds = 3f;
        private const float RetrySeconds = 1.5f;
        private const float BackoffSeconds = 5f;
        private const float NotTrackedSeconds = 30f;
        private const int MaxEntries = 2048;

        private sealed class Entry
        {
            public StationStatus? Status;
            public float FetchedAt = -999f;
            public float NextAsk = -999f;

            /// <summary>The server answered but has no station by this id in reach (not one it feeds, or too far): say nothing about it.</summary>
            public bool NotTracked;
        }

        private static readonly Dictionary<ZdoRef, Entry> Entries = new Dictionary<ZdoRef, Entry>();

        public static StationStatus? Get(ZdoRef id) => Entries.TryGetValue(id, out Entry e) ? e.Status : null;

        public static bool IsNotTracked(ZdoRef id) => Entries.TryGetValue(id, out Entry e) && e.NotTracked;

        public static void Clear() => Entries.Clear();

        public static void Put(StationStatus status)
        {
            if (Entries.Count >= MaxEntries && !Entries.ContainsKey(status.Id))
            {
                Entries.Clear(); // a long session on a big base: start over rather than grow without bound
            }
            if (!Entries.TryGetValue(status.Id, out Entry e))
            {
                e = new Entry();
                Entries[status.Id] = e;
            }
            e.Status = status;
            e.FetchedAt = Time.unscaledTime;
            e.NotTracked = false;
        }

        /// <summary>Asks the server for this station's status unless it is fresh or was asked about a moment ago. Failures back off, so a station the server will not describe is not asked about every frame.</summary>
        public static void Refresh(ZdoRef id)
        {
            if (!LinkClient.Has(Feature.Production))
            {
                return;
            }
            float now = Time.unscaledTime;
            if (!Entries.TryGetValue(id, out Entry e))
            {
                e = new Entry();
                Entries[id] = e;
            }
            if (now < e.NextAsk || (e.Status != null && now - e.FetchedAt < FreshSeconds))
            {
                return;
            }
            e.NextAsk = now + RetrySeconds; // while the answer is in flight

            QueryStationsReq query = new QueryStationsReq { Mode = QueryStationsReq.ModeIds };
            query.Ids.Add(id);
            Entry entry = e;
            if (!LinkClient.Request(Op.QueryStations, query.Write, (status, body) =>
            {
                if (status != Status.Ok || body == null)
                {
                    entry.NextAsk = Time.unscaledTime + BackoffSeconds; // rate-limited, busy, out of range, timed out: try again later
                    return;
                }
                bool found = false;
                foreach (StationStatus s in StationStatus.ReadList(body))
                {
                    Put(s);
                    found |= s.Id == id;
                }
                if (!found)
                {
                    entry.NotTracked = true;
                    entry.NextAsk = Time.unscaledTime + NotTrackedSeconds;
                }
            }))
            {
                e.NextAsk = now + 0.5f; // could not even send (rate limit): soon, not now
            }
        }
    }
}
