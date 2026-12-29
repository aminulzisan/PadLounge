using System;
using System.Collections.Generic;

namespace PadLounge.Input
{
    /// <summary>
    /// Turns raw controller readings into events: presses, releases, held repeats, and the Guide tap and hold.
    /// Has no Windows dependencies, so its timing rules are unit tested.
    /// </summary>
    internal sealed class PadTracker
    {
        public const int RepeatDelayMs = 380;
        public const int RepeatFastMs = 60;
        public const int GuideHoldMs = 550;

        const PadButton Repeating =
            PadButton.Up | PadButton.Down | PadButton.Left | PadButton.Right |
            PadButton.StickUp | PadButton.StickDown | PadButton.StickLeft | PadButton.StickRight |
            PadButton.X | PadButton.L1 | PadButton.R1;
        const PadButton StickDirections = PadButton.StickUp | PadButton.StickDown | PadButton.StickLeft | PadButton.StickRight;
        const PadButton ChordPair = PadButton.View | PadButton.Menu;

        readonly long[] _nextRepeat = new long[32];
        readonly int[] _repeats = new int[32];
        PadButton _down;
        PadButton _armed;          // View or Menu held, waiting to see whether this becomes the chord
        bool _chordUsed;
        long _guideSince = -1;
        bool _guideHeld;

        public bool ChordEnabled = true;

        public void Update(in PadState s, long now, List<PadEvent> output)
        {
            var logical = s.Buttons & ~(StickDirections | PadButton.L2 | PadButton.R2);
            if (s.L2 > (Has(_down, PadButton.L2) ? 0.35f : 0.5f)) logical |= PadButton.L2;
            if (s.R2 > (Has(_down, PadButton.R2) ? 0.35f : 0.5f)) logical |= PadButton.R2;
            logical |= StickDirection(s.LX, s.LY, (_down & StickDirections) != 0);

            UpdateGuide(logical, now, output);
            UpdatePair(logical, output);

            var ignored = PadButton.Guide | ChordPair;
            var pressed = logical & ~_down & ~ignored;
            var released = _down & ~logical & ~ignored;

            for (int bit = 0; bit < 24; bit++)
            {
                var b = (PadButton)(1u << bit);
                if ((released & b) != 0) output.Add(new PadEvent(PadEventKind.Release, b));
                if ((pressed & b) != 0)
                {
                    output.Add(new PadEvent(PadEventKind.Press, b));
                    _nextRepeat[bit] = now + RepeatDelayMs;
                    _repeats[bit] = 0;
                }
                else if ((logical & Repeating & b) != 0 && now >= _nextRepeat[bit])
                {
                    output.Add(new PadEvent(PadEventKind.Repeat, b));
                    _repeats[bit]++;
                    // Start gently, then speed up for long lists.
                    _nextRepeat[bit] = now + Math.Max(RepeatFastMs, 120 - _repeats[bit] * 8);
                }
            }
            _down = logical;
        }

        /// <summary>Forgets everything held and reports the releases, for when a controller disconnects.</summary>
        public void Reset(List<PadEvent> output)
        {
            for (int bit = 0; bit < 24; bit++)
            {
                var b = (PadButton)(1u << bit);
                if ((_down & b) != 0 && (b & (ChordPair | PadButton.Guide)) == 0) output.Add(new PadEvent(PadEventKind.Release, b));
            }
            _down = 0; _armed = 0; _chordUsed = false; _guideSince = -1; _guideHeld = false;
        }

        void UpdateGuide(PadButton logical, long now, List<PadEvent> output)
        {
            var chord = ChordEnabled && (logical & ChordPair) == ChordPair;
            if (chord) _chordUsed = true;
            var active = Has(logical, PadButton.Guide) || chord;

            if (active)
            {
                if (_guideSince < 0) { _guideSince = now; _guideHeld = false; }
                else if (!_guideHeld && now - _guideSince >= GuideHoldMs)
                {
                    _guideHeld = true;
                    output.Add(new PadEvent(PadEventKind.GuideHold));
                }
            }
            else if (_guideSince >= 0)
            {
                if (!_guideHeld) output.Add(new PadEvent(PadEventKind.GuideTap));
                _guideSince = -1;
            }
        }

        // View and Menu report their press on release, so pressing both never triggers either one alone.
        void UpdatePair(PadButton logical, List<PadEvent> output)
        {
            foreach (var b in new[] { PadButton.View, PadButton.Menu })
            {
                if (Has(logical, b)) _armed |= b;
                else if (Has(_armed, b))
                {
                    _armed &= ~b;
                    if (!_chordUsed)
                    {
                        output.Add(new PadEvent(PadEventKind.Press, b));
                        output.Add(new PadEvent(PadEventKind.Release, b));
                    }
                }
            }
            if ((logical & ChordPair) == 0) _chordUsed = false;
        }

        static PadButton StickDirection(float x, float y, bool engaged)
        {
            var limit = engaged ? 0.4f : 0.6f;
            if (Math.Max(Math.Abs(x), Math.Abs(y)) < limit) return PadButton.None;
            if (Math.Abs(x) > Math.Abs(y)) return x > 0 ? PadButton.StickRight : PadButton.StickLeft;
            return y > 0 ? PadButton.StickUp : PadButton.StickDown;
        }

        static bool Has(PadButton set, PadButton b) => (set & b) != 0;
    }
}
