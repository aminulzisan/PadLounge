using System;
using System.Collections.Generic;
using System.Linq;

namespace PadLounge.Input
{
    /// <summary>
    /// Asks for one button after another on a gamepad and builds the map from the answers. It has no user interface of its own.
    /// Once they are known, the confirm button skips a question and the back button returns to the one before.
    /// </summary>
    internal sealed class PadSetup
    {
        public enum Result { Nothing, Learned, Skipped, Previous, AlreadyUsed, Cancelled }

        /// <summary>One question. Target is a name from <see cref="PadMap"/>.</summary>
        public sealed class Step
        {
            public readonly string Target, Ask, Detail;
            public Step(string target, string ask, string detail) { Target = target; Ask = ask; Detail = detail; }
            public bool IsStick => Target.Length == 2 && (Target[1] == 'X' || Target[1] == 'Y');
            public bool IsTrigger => Target is "L2" or "R2";
        }

        const string Four = "One of the four under your right thumb", Pad = "The four directions under your left thumb";
        public static readonly Step[] Steps =
        {
            new("A", "Press the bottom button", Four), new("B", "Press the right-hand button", Four),
            new("X", "Press the left-hand button", Four), new("Y", "Press the top button", Four),
            new("Up", "Press up", Pad), new("Down", "Press down", Pad), new("Left", "Press left", Pad), new("Right", "Press right", Pad),
            new("L1", "Press the left shoulder button", "The upper one"), new("R1", "Press the right shoulder button", "The upper one"),
            new("L2", "Pull the left trigger", "The lower shoulder button"), new("R2", "Pull the right trigger", "The lower shoulder button"),
            new("View", "Press the small button on the left", "Often called Select, Share, Create or Back"),
            new("Menu", "Press the small button on the right", "Often called Start or Options"),
            new("L3", "Click the left stick", "Push it in like a button"), new("R3", "Click the right stick", "Push it in like a button"),
            new("Guide", "Press the logo button", "In the middle. Skip this if there is none"),
            new("LX", "Push the left stick right", "All the way, then let go"), new("LY", "Push the left stick up", "All the way, then let go"),
            new("RX", "Push the right stick right", "All the way, then let go"), new("RY", "Push the right stick up", "All the way, then let go"),
        };

        const int SettleMs = 250, GiveUpMs = 3000, SteadyMs = 30, HoldMs = 1000;
        readonly string[] _found = new string[Steps.Length];
        HidReading _rest, _candidate;
        long _candidateSince, _started = -1, _seenSince, _backSince = -1;
        string _seen;
        bool _released = true;
        int _trigger = -1;

        public int Index { get; private set; }
        public bool Finished => Index >= Steps.Length;
        public Step Current => Finished ? null : Steps[Index];
        public string Map => string.Join(";", _found.Select((f, i) => f == null ? null : Steps[i].Target + "=" + f).Where(t => t != null));

        /// <summary>The first question has no way around it: without a confirm button nothing can be used.</summary>
        public bool CanSkip => !Finished && Index > 0;

        public Result Skip()
        {
            if (!CanSkip) return Result.Nothing;
            _found[Index++] = null;
            return Result.Skipped;
        }

        public Result Previous()
        {
            if (Index == 0) return Result.Cancelled;
            _found[--Index] = null;
            return Result.Previous;
        }

        HidReading _last;

        /// <summary>Goes through what the gamepad said since the last time, then through the time that has passed since.</summary>
        public IEnumerable<Result> Update(IEnumerable<(HidReading Reading, long At)> readings, long ms)
        {
            foreach (var (reading, at) in readings)
            {
                if (_last != null) yield return Update(_last, at);
                yield return Update(_last = reading, at);
            }
            if (_last != null) yield return Update(_last, ms);
        }

        public Result Update(HidReading now, long ms)
        {
            if (_started < 0) _started = ms;
            if (_rest == null) { Settle(now, ms); return Result.Nothing; }

            var pressed = PadLearner.Pressed(_rest, now, false);
            if (_backSince >= 0)
            {
                if (pressed == _found[1] && ms - _backSince >= HoldMs) { _backSince = -1; _released = false; return Result.Cancelled; }
                if (pressed == _found[1]) return Result.Nothing;
                _backSince = -1;
                _released = false;
                return Previous();
            }
            if (!_released)
            {
                AddTravel(now);
                if (!PadLearner.IsAtRest(_rest, now)) return Result.Nothing;
                _released = true;
                _trigger = -1;
            }
            if (Finished) return Result.Nothing;

            var isSkip = Index > 0 && pressed != null && pressed == _found[0];
            var isBack = Index > 1 && pressed != null && pressed == _found[1];
            var found = Current.IsStick && !isSkip && !isBack ? PadLearner.Pressed(_rest, now, true) : pressed;
            if (found != _seen) { _seen = found; _seenSince = ms; }
            if (found == null || ms - _seenSince < SteadyMs) return Result.Nothing;

            _seen = null;
            if (isBack) { _backSince = ms; return Result.Nothing; }
            _released = false;
            if (isSkip) return Skip();
            if (IsUsed(found)) return Result.AlreadyUsed;
            if (Current.IsTrigger) _trigger = Index;
            _found[Index++] = found;
            return Result.Learned;
        }

        /// <summary>Learns how the gamepad looks untouched. A button that never lets go is taken as normal after a while.</summary>
        void Settle(HidReading now, long ms)
        {
            var untouched = now.Buttons == 0 && now.Hat == 0 || ms - _started > GiveUpMs;
            if (!untouched || _candidate == null || !PadLearner.IsAtRest(_candidate, now)) { _candidate = now; _candidateSince = ms; }
            else if (ms - _candidateSince >= SettleMs) _rest = now;
        }

        /// <summary>Many triggers are a button and an axis at once. The axis also tells how far they are pulled.</summary>
        void AddTravel(HidReading now)
        {
            if (_trigger < 0) return;
            var axes = now.Copy();
            axes.Buttons = _rest.Buttons;
            axes.Hat = _rest.Hat;
            var axis = PadLearner.Pressed(_rest, axes, false);
            if (axis == null || _found[_trigger] == null || _found[_trigger].Split('|').Contains(axis) || IsUsed(axis)) return;
            _found[_trigger] += "|" + axis;
        }

        bool IsUsed(string source)
        {
            for (int i = 0; i < Steps.Length; i++)
            {
                if (_found[i] == null || i == Index) continue;
                // Simple gamepads send the same signal for the left stick and the directions, so those two may share it.
                if (Current?.IsStick == true) { if (Steps[i].IsStick && _found[i].Substring(1) == source.Substring(1)) return true; }
                else if (_found[i].Split('|').Contains(source)) return true;
            }
            return false;
        }
    }
}
