#nullable enable
using System;
using AliceLink;

namespace Alice.Crafting
{
    /// <summary>
    /// How long to wait before asking the server for materials again after it said no. Plain data in, plain data out (no game
    /// types), so tests/LinkTests runs it. A refusal that cannot change in a moment (not allowed, switched off, too far) must not be
    /// re-asked every second and a half for as long as the hammer is out; one that can (a chest was open, someone else took the stack)
    /// should be.
    /// </summary>
    internal static class RetryPolicy
    {
        public const float Quick = 1.5f;
        public const float Short = 3f;
        public const float Long = 15f;

        public static float AfterFailure(Status status)
        {
            switch (status)
            {
                case Status.Denied:
                case Status.Disabled:
                case Status.OutOfRange:
                case Status.NotFound:
                case Status.BadRequest:
                    return Long;
                case Status.Insufficient:
                    return Short;
                default:
                    return Quick; // Busy, RateLimited, Stale, a timeout: the world is expected to change in a moment
            }
        }
    }

    /// <summary>
    /// When to ask the game to save the character after a craft that used chest materials. The chests change the moment the server
    /// reserves; the character is only written to disk when the game autosaves (every 30 minutes), so a crash in between leaves the chests
    /// short while the character forgets the craft. This keeps that window to seconds without saving after every single craft:
    /// the first craft schedules a save a few seconds out (a burst of crafts shares it, and later ones never push it later), and
    /// saves are never closer together than the minimum gap.
    /// </summary>
    internal sealed class SaveSchedule
    {
        private readonly float _settleSeconds;
        private readonly float _minGapSeconds;
        private float _due = -1f;
        private float _lastSave = -1e9f;

        public SaveSchedule(float settleSeconds, float minGapSeconds)
        {
            _settleSeconds = settleSeconds;
            _minGapSeconds = minGapSeconds;
        }

        public bool Pending => _due >= 0f;

        /// <summary>A craft that used chest materials has just been committed.</summary>
        public void Request(float now)
        {
            if (_due >= 0f)
            {
                return; // one is already coming, and it will include this craft
            }
            _due = Math.Max(now + _settleSeconds, _lastSave + _minGapSeconds);
        }

        public bool Due(float now) => _due >= 0f && now >= _due;

        /// <summary>The save was made (or deliberately skipped): the next request starts a new schedule.</summary>
        public void Done(float now)
        {
            _lastSave = now;
            _due = -1f;
        }
    }
}
