using System;
using System.Collections.Generic;

namespace PadLounge.Input
{
    [Flags]
    internal enum PadButton : uint
    {
        None = 0,
        A = 1u << 0, B = 1u << 1, X = 1u << 2, Y = 1u << 3,
        Up = 1u << 4, Down = 1u << 5, Left = 1u << 6, Right = 1u << 7,
        L1 = 1u << 8, R1 = 1u << 9, L3 = 1u << 10, R3 = 1u << 11,
        View = 1u << 12, Menu = 1u << 13, Guide = 1u << 14,
        L2 = 1u << 15, R2 = 1u << 16, Touch = 1u << 17,
        // Left stick pushed far enough to count as a direction.
        StickUp = 1u << 20, StickDown = 1u << 21, StickLeft = 1u << 22, StickRight = 1u << 23,
        // Never pressed. They only name the whole stick or pad in hints and help.
        LeftStick = 1u << 24, RightStick = 1u << 25, DPad = 1u << 26,
    }

    internal static class PadButtons
    {
        /// <summary>Menus treat the left stick like the D-pad.</summary>
        public static PadButton AsDirection(this PadButton b) => b switch
        {
            PadButton.StickUp => PadButton.Up, PadButton.StickDown => PadButton.Down,
            PadButton.StickLeft => PadButton.Left, PadButton.StickRight => PadButton.Right,
            _ => b,
        };

        /// <summary>Exchanges confirm and back.</summary>
        public static PadButton Swap(this PadButton b) => b == PadButton.A ? PadButton.B : b == PadButton.B ? PadButton.A : b;
    }

    internal enum PadFamily { Xbox, PlayStation }

    /// <summary>One controller reading. Sticks run from -1 to 1 with up and right positive; triggers from 0 to 1.</summary>
    internal struct PadState
    {
        public PadButton Buttons;
        public float LX, LY, RX, RY, L2, R2;
        public bool TouchActive;
        public int TouchId, TouchX, TouchY;
        public int Battery;       // percent, or -1 when the controller does not report it
        public bool Charging;

        public bool IsActive =>
            Buttons != 0 || TouchActive || L2 > 0.2f || R2 > 0.2f ||
            Math.Abs(LX) > 0.3f || Math.Abs(LY) > 0.3f || Math.Abs(RX) > 0.3f || Math.Abs(RY) > 0.3f;
    }

    internal enum PadEventKind { Press, Release, Repeat, GuideTap, GuideHold }

    internal readonly struct PadEvent
    {
        public readonly PadEventKind Kind;
        public readonly PadButton Button;
        public PadEvent(PadEventKind kind, PadButton button = PadButton.None) { Kind = kind; Button = button; }
        public override string ToString() => Kind + " " + Button;
    }

    /// <summary>Everything that happened on the active controller during one poll.</summary>
    internal sealed class PadFrame
    {
        public PadState State;
        public float Dt;
        public long Now;
        public readonly List<PadEvent> Events = new();
    }

    /// <summary>A physical or simulated controller.</summary>
    internal interface IPad
    {
        string Id { get; }
        string Name { get; }
        PadFamily Family { get; }
        bool Connected { get; }
        bool TryRead(out PadState state);
        void Rumble(float low, float high);
    }

    /// <summary>What a button does while you are controlling the desktop.</summary>
    internal enum PadAction
    {
        None, LeftClick, RightClick, MiddleClick, Escape, Enter, Tab, Space, Backspace, Delete,
        Keyboard, SwitchApps, StartMenu, TaskView, Back, Forward, NextTab, PreviousTab, PageUp, PageDown,
        Copy, Paste, Undo, PlayPause, VolumeUp, VolumeDown, Screenshot, PrecisionCursor, WindowControl, OpenHome
    }

    internal static class ButtonMap
    {
        public static readonly PadButton[] Mappable =
        {
            PadButton.A, PadButton.B, PadButton.X, PadButton.Y, PadButton.L1, PadButton.R1, PadButton.L2, PadButton.R2,
            PadButton.L3, PadButton.R3, PadButton.View, PadButton.Menu, PadButton.Touch
        };

        public static PadAction Default(PadButton b) => b switch
        {
            PadButton.A => PadAction.LeftClick,
            PadButton.B => PadAction.Escape,
            PadButton.X => PadAction.RightClick,
            PadButton.Y => PadAction.Keyboard,
            PadButton.L1 => PadAction.Back,
            PadButton.R1 => PadAction.Forward,
            PadButton.L2 => PadAction.PrecisionCursor,
            PadButton.R2 => PadAction.WindowControl,
            PadButton.L3 => PadAction.MiddleClick,
            PadButton.R3 => PadAction.StartMenu,
            PadButton.View => PadAction.SwitchApps,
            PadButton.Menu => PadAction.Enter,
            PadButton.Touch => PadAction.LeftClick,
            _ => PadAction.None,
        };

        public static string Label(PadAction a) => a switch
        {
            PadAction.None => "Nothing",
            PadAction.LeftClick => "Left click",
            PadAction.RightClick => "Right click",
            PadAction.MiddleClick => "Middle click",
            PadAction.Keyboard => "On-screen keyboard",
            PadAction.SwitchApps => "Switch apps",
            PadAction.StartMenu => "Start menu",
            PadAction.TaskView => "Task view",
            PadAction.Back => "Browser back",
            PadAction.Forward => "Browser forward",
            PadAction.NextTab => "Next tab",
            PadAction.PreviousTab => "Previous tab",
            PadAction.PageUp => "Page up",
            PadAction.PageDown => "Page down",
            PadAction.PlayPause => "Play or pause",
            PadAction.VolumeUp => "Volume up",
            PadAction.VolumeDown => "Volume down",
            PadAction.PrecisionCursor => "Slow cursor (hold)",
            PadAction.WindowControl => "Move windows (hold)",
            PadAction.OpenHome => "Open PadLounge",
            _ => a.ToString(),
        };
    }

    internal static class Sticks
    {
        /// <summary>Radial dead zone, rescaled so movement starts smoothly from zero at its edge.</summary>
        public static void ApplyDeadZone(ref float x, ref float y, float deadZone)
        {
            var length = (float)Math.Sqrt(x * x + y * y);
            if (length <= deadZone) { x = 0; y = 0; return; }
            var scaled = Math.Min(1f, (length - deadZone) / (0.96f - deadZone));
            x = x / length * scaled;
            y = y / length * scaled;
        }

        /// <summary>Raises the stick's distance to a power: fine control near the centre, full speed at the edge.</summary>
        public static void ApplyCurve(ref float x, ref float y, float power)
        {
            var length = (float)Math.Sqrt(x * x + y * y);
            if (length <= 0) return;
            var gain = (float)Math.Pow(length, power) / length;
            x *= gain;
            y *= gain;
        }
    }
}
