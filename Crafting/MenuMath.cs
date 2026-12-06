#nullable enable
using System;
using System.Collections.Generic;

namespace Alice.Crafting
{
    /// <summary>
    /// Marks the stretch of code in which the game is only DRAWING a menu (building the crafting window's recipe list, colouring the build
    /// menu's piece icons). Inside it, "do you have the materials?" may be answered with what the chests appear to hold; outside it the answer
    /// stays exact (bag, or bag + a granted reservation), because outside it the same question decides whether a craft or a placement goes
    /// ahead - and a yes there with no reservation behind it would let the game take less than the cost.
    ///
    /// Plain data so tests/LinkTests can run it. Opened by a Harmony prefix and closed by a finalizer (which runs even when the game throws),
    /// and stamped with the frame it was opened in: a scope somehow left open is ignored from the next frame on and reset by the next Enter.
    /// </summary>
    internal sealed class MenuScope
    {
        private int _depth;
        private int _frame = int.MinValue;

        public void Enter(int frame)
        {
            if (_frame != frame)
            {
                _frame = frame;
                _depth = 0; // a scope left open in an earlier frame is forgotten, not inherited
            }
            _depth++;
        }

        public void Exit()
        {
            if (_depth > 0)
            {
                _depth--;
            }
        }

        public bool Open(int frame) => _depth > 0 && _frame == frame;
    }

    /// <summary>What a menu may SHOW as makeable. No game types; exhaustively tested in tests/LinkTests.</summary>
    internal static class MenuMath
    {
        /// <summary>The largest amount of one item a reservation can carry (a u16 on the wire; Escrow.Reserve refuses anything above it).</summary>
        public const int MaxAmount = ushort.MaxValue;

        /// <summary>
        /// True when the bag alone does NOT cover the requirement but the bag plus the chests would, by the very rules a reservation is made
        /// under: every missing item is a stackable material (the only kind the server takes), the chests appear to hold all that is missing
        /// of it, and the request fits the wire (at most <paramref name="maxLines"/> different items, each within <see cref="MaxAmount"/>).
        ///
        /// Never true when the bag covers everything: vanilla's own answer stands there, and this is only consulted after vanilla said no.
        /// ADVISORY: no item moves because of this answer. It decides what a menu draws and whether the craft button is live; the server's
        /// reservation is what makes a craft or a placement real.
        /// </summary>
        public static bool Shows(IEnumerable<Need> required, Func<string, int> bag, Func<string, int> chests, Func<string, bool> stackable, int maxLines)
        {
            List<Need> lack = EscrowMath.Shortfall(required, bag);
            if (lack.Count == 0 || lack.Count > maxLines)
            {
                return false;
            }
            foreach (Need need in lack)
            {
                if (need.Amount > MaxAmount || !stackable(need.Item) || chests(need.Item) < need.Amount)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
