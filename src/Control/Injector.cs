using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using PadLounge.Core;
using static PadLounge.Control.Native;

namespace PadLounge.Control
{
    internal enum MouseKey { Left, Right, Middle }

    internal static class Vk
    {
        public const ushort Back = 0x08, Tab = 0x09, Enter = 0x0D, Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Escape = 0x1B, Space = 0x20,
            PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
            PrintScreen = 0x2C, Insert = 0x2D, Delete = 0x2E, LWin = 0x5B, F1 = 0x70,
            BrowserBack = 0xA6, BrowserForward = 0xA7, VolumeMute = 0xAD, VolumeDown = 0xAE, VolumeUp = 0xAF,
            NextTrack = 0xB0, PreviousTrack = 0xB1, PlayPause = 0xB3;
    }

    /// <summary>
    /// When PadLounge runs with a simulated controller, it may only touch PadLounge's own windows and the test window,
    /// so an automated test can never click or type in the programs of the person using the PC.
    /// </summary>
    internal static class TestGuard
    {
        /// <summary>Set for every simulated run: input and window changes then only reach PadLounge and its own test program.</summary>
        public static bool Active;
        /// <summary>PadLounge's windows are drawn outside the screen and never take focus, so a test can run while someone uses the PC.</summary>
        public static bool OffScreen;

        static readonly System.Text.StringBuilder Sent = new();
        static POINT _cursor = new() { X = 400, Y = 400 };

        /// <summary>Notes what would have been sent. An off-screen run never sends real input.</summary>
        public static void Record(INPUT[] inputs)
        {
            lock (Sent)
                foreach (var i in inputs)
                {
                    var m = i.U.Mouse;
                    var k = i.U.Key;
                    if (i.Type == 1) Sent.Append((k.Flags & 4) != 0 ? (k.Flags & 2) != 0 ? "" : "text:" + (char)k.Scan + " " : ((k.Flags & 2) != 0 ? "up:" : "down:") + k.Vk + " ");
                    else if ((m.Flags & 1) != 0)
                        _cursor = new POINT
                        {
                            X = GetSystemMetrics(76) + (int)((long)m.X * GetSystemMetrics(78) / 65536),
                            Y = GetSystemMetrics(77) + (int)((long)m.Y * GetSystemMetrics(79) / 65536),
                        };
                    else Sent.Append((m.Flags & 0x1800) != 0 ? "wheel:" + m.Data + " " : "mouse:" + m.Flags + " ");
                }
        }

        /// <summary>What was recorded since the last call, and where the pretend cursor is.</summary>
        public static string TakeSent() { lock (Sent) { var s = $"cursor:{_cursor.X},{_cursor.Y} {Sent}"; Sent.Clear(); return s; } }

        public static POINT Cursor { get { lock (Sent) return _cursor; } }

        public static bool Blocks(IntPtr window)
        {
            if (!Active) return false;
            GetWindowThreadProcessId(window, out var pid);
            return !WindowManager.IsOwn(window) && !WindowManager.ProcessPath(pid).EndsWith("\\PadLounge.Tests.exe", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Sends mouse and keyboard input to whatever has focus, exactly as real hardware would.</summary>
    internal static class Injector
    {
        internal static readonly int InputSize = Marshal.SizeOf(typeof(INPUT));

        static void Send(params INPUT[] inputs)
        {
            if (TestGuard.Blocks(WindowManager.Front)) return;
            if (TestGuard.OffScreen) { TestGuard.Record(inputs); return; }
            if (SendInput((uint)inputs.Length, inputs, InputSize) != inputs.Length)
                Log.Warn("Windows blocked simulated input, error " + Marshal.GetLastWin32Error());
        }

        static INPUT Mouse(uint flags, int x = 0, int y = 0, int data = 0) =>
            new() { Type = 0, U = new INPUTUNION { Mouse = new MOUSEINPUT { X = x, Y = y, Data = data, Flags = flags } } };

        static INPUT KeyInput(ushort vk, bool up)
        {
            uint flags = up ? 2u : 0u;
            if (IsExtended(vk)) flags |= 1;
            return new INPUT { Type = 1, U = new INPUTUNION { Key = new KEYBDINPUT { Vk = vk, Scan = (ushort)MapVirtualKey(vk, 0), Flags = flags } } };
        }

        static bool IsExtended(ushort vk) =>
            vk is >= Vk.PageUp and <= Vk.Down or Vk.Insert or Vk.Delete or Vk.LWin or Vk.PrintScreen or >= Vk.BrowserBack and <= Vk.PlayPause;

        public static POINT Cursor { get { if (TestGuard.OffScreen) return TestGuard.Cursor; GetCursorPos(out var p); return p; } }

        /// <summary>Moves the cursor to a physical pixel anywhere on the virtual desktop.</summary>
        public static void MoveTo(int x, int y)
        {
            int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
            if (vw < 2 || vh < 2) return;
            // Aim for the middle of the target pixel so rounding never lands on its neighbour.
            var nx = (int)(((x - vx) * 65536L + 32768) / vw);
            var ny = (int)(((y - vy) * 65536L + 32768) / vh);
            Send(Mouse(0x0001 | 0x8000 | 0x4000, nx, ny));
        }

        public static void Button(MouseKey key, bool down)
        {
            uint flag = key switch
            {
                MouseKey.Left => down ? 0x0002u : 0x0004u,
                MouseKey.Right => down ? 0x0008u : 0x0010u,
                _ => down ? 0x0020u : 0x0040u,
            };
            Send(Mouse(flag));
        }

        public static void Wheel(int amount, bool horizontal) => Send(Mouse(horizontal ? 0x1000u : 0x0800u, data: amount));

        /// <summary>Presses a key, optionally with modifiers held around it.</summary>
        public static void Tap(ushort vk, params ushort[] modifiers)
        {
            var list = new List<INPUT>(modifiers.Length * 2 + 2);
            foreach (var m in modifiers) list.Add(KeyInput(m, false));
            list.Add(KeyInput(vk, false));
            list.Add(KeyInput(vk, true));
            for (int i = modifiers.Length - 1; i >= 0; i--) list.Add(KeyInput(modifiers[i], true));
            Send(list.ToArray());
        }

        /// <summary>Types text as Unicode, so it does not depend on the active keyboard layout.</summary>
        public static void Text(string text)
        {
            var list = new List<INPUT>(text.Length * 2);
            foreach (var c in text)
            {
                list.Add(new INPUT { Type = 1, U = new INPUTUNION { Key = new KEYBDINPUT { Scan = c, Flags = 4 } } });
                list.Add(new INPUT { Type = 1, U = new INPUTUNION { Key = new KEYBDINPUT { Scan = c, Flags = 4 | 2 } } });
            }
            if (list.Count > 0) Send(list.ToArray());
        }

        /// <summary>An empty mouse event. Windows then treats PadLounge as the latest input source and lets it change focus.</summary>
        public static void Nudge() => SendInput(1, new[] { Mouse(0) }, InputSize);
    }
}
