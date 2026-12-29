using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PadLounge.Core;
using static PadLounge.Control.Native;

namespace PadLounge.Control
{
    internal enum SnapZone { None, Left, Right, Maximized, TopLeft, TopRight, BottomLeft, BottomRight, Minimized }
    internal enum Direction { Up, Down, Left, Right }

    /// <summary>Where a window goes when you push it in a direction. Pure logic, unit tested.</summary>
    internal static class SnapLogic
    {
        public static SnapZone Next(SnapZone from, Direction d) => (from, d) switch
        {
            (SnapZone.Left, Direction.Up) => SnapZone.TopLeft,
            (SnapZone.Left, Direction.Down) => SnapZone.BottomLeft,
            (SnapZone.Left, Direction.Right) => SnapZone.None,
            (SnapZone.Right, Direction.Up) => SnapZone.TopRight,
            (SnapZone.Right, Direction.Down) => SnapZone.BottomRight,
            (SnapZone.Right, Direction.Left) => SnapZone.None,
            (SnapZone.TopLeft, Direction.Right) => SnapZone.TopRight,
            (SnapZone.TopLeft, Direction.Down) => SnapZone.Left,
            (SnapZone.TopRight, Direction.Left) => SnapZone.TopLeft,
            (SnapZone.TopRight, Direction.Down) => SnapZone.Right,
            (SnapZone.BottomLeft, Direction.Right) => SnapZone.BottomRight,
            (SnapZone.BottomLeft, Direction.Up) => SnapZone.Left,
            (SnapZone.BottomRight, Direction.Left) => SnapZone.BottomLeft,
            (SnapZone.BottomRight, Direction.Up) => SnapZone.Right,
            (SnapZone.TopLeft, Direction.Up) or (SnapZone.TopRight, Direction.Up) => SnapZone.Maximized,
            (SnapZone.BottomLeft, Direction.Down) or (SnapZone.BottomRight, Direction.Down) => SnapZone.Minimized,
            (SnapZone.Maximized, Direction.Down) => SnapZone.None,
            (SnapZone.None, Direction.Down) => SnapZone.Minimized,
            (_, Direction.Left) => SnapZone.Left,
            (_, Direction.Right) => SnapZone.Right,
            (_, Direction.Up) => SnapZone.Maximized,
            _ => from,
        };

        public static RECT Area(SnapZone zone, RECT work)
        {
            int mx = work.Left + work.Width / 2, my = work.Top + work.Height / 2;
            return zone switch
            {
                SnapZone.Left => new RECT(work.Left, work.Top, mx, work.Bottom),
                SnapZone.Right => new RECT(mx, work.Top, work.Right, work.Bottom),
                SnapZone.TopLeft => new RECT(work.Left, work.Top, mx, my),
                SnapZone.TopRight => new RECT(mx, work.Top, work.Right, my),
                SnapZone.BottomLeft => new RECT(work.Left, my, mx, work.Bottom),
                SnapZone.BottomRight => new RECT(mx, my, work.Right, work.Bottom),
                SnapZone.None => new RECT(work.Left + work.Width / 6, work.Top + work.Height / 8, work.Right - work.Width / 6, work.Bottom - work.Height / 8),
                _ => work,
            };
        }
    }

    internal sealed class AppWindow
    {
        public IntPtr Handle;
        public string Title;
        public uint ProcessId;
        public string ProcessPath;
        public string Aumid;
        public bool Minimized;
    }

    /// <summary>Lists, focuses, moves, snaps and closes other programs' windows.</summary>
    internal static class WindowManager
    {
        static readonly uint OwnProcess = (uint)Process.GetCurrentProcess().Id;
        static readonly Dictionary<IntPtr, SnapZone> Zones = new();
        static readonly Guid PropertyStoreId = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");

        // ---- Finding windows -------------------------------------------------------------------------------------

        /// <summary>The windows you would see in Alt+Tab, most recently used first.</summary>
        public static List<AppWindow> List()
        {
            var list = new List<AppWindow>();
            EnumWindows((h, _) =>
            {
                if (IsSwitchable(h))
                {
                    GetWindowThreadProcessId(h, out var pid);
                    if (pid != OwnProcess)
                        list.Add(new AppWindow { Handle = h, Title = Title(h), ProcessId = pid, ProcessPath = ProcessPath(pid), Aumid = Aumid(h), Minimized = IsIconic(h) });
                }
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static bool IsSwitchable(IntPtr h)
        {
            if (!IsWindowVisible(h)) return false;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0) return false;
            if (GetWindow(h, 4) != IntPtr.Zero && (ex & WS_EX_APPWINDOW) == 0) return false;
            if ((ex & WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return false;
            return Title(h).Length > 0 && !IsShell(h);
        }

        /// <summary>True for the desktop, taskbar and Start, which must never be moved or closed.</summary>
        public static bool IsShell(IntPtr h)
        {
            if (h == IntPtr.Zero || h == GetShellWindow()) return true;
            return ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow"
                or "XamlExplorerHostIslandWindow" or "TopLevelWindowForOverflowXamlIsland";
        }

        public static bool IsOwn(IntPtr h) { GetWindowThreadProcessId(h, out var pid); return pid == OwnProcess; }

        public static string Title(IntPtr h) { var b = new StringBuilder(512); GetWindowText(h, b, b.Capacity); return b.ToString(); }
        public static string ClassName(IntPtr h) { var b = new StringBuilder(256); GetClassName(h, b, b.Capacity); return b.ToString(); }

        public static string ProcessPath(uint pid)
        {
            var process = OpenProcess(0x1000, false, pid);       // query limited information
            if (process == IntPtr.Zero) return "";
            try
            {
                var b = new StringBuilder(1024);
                var size = b.Capacity;
                return QueryFullProcessImageName(process, 0, b, ref size) ? b.ToString() : "";
            }
            finally { CloseHandle(process); }
        }

        public static bool IsElevated(uint pid)
        {
            var process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5;
            try
            {
                if (!OpenProcessToken(process, 8, out var token)) return Marshal.GetLastWin32Error() == 5;
                try { return GetTokenInformation(token, 20, out var elevated, 4, out _) && elevated != 0; }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(process); }
        }

        public static string Aumid(IntPtr h)
        {
            var iid = PropertyStoreId;
            if (SHGetPropertyStoreForWindow(h, ref iid, out var store) != 0 || store == null) return "";
            try
            {
                var key = new PROPERTYKEY { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
                if (store.GetValue(ref key, out var value) != 0) return "";
                var text = value.Type == 31 ? Marshal.PtrToStringUni(value.Value) : "";
                PropVariantClear(ref value);
                return text ?? "";
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        // ---- Focus and state -------------------------------------------------------------------------------------

        /// <summary>The window in front. Off-screen test runs keep their own idea of it, so they never touch the real one.</summary>
        public static IntPtr Front => TestGuard.OffScreen ? _pretendFront : GetForegroundWindow();
        static IntPtr _pretendFront;

        public static void Focus(IntPtr h)
        {
            if (!IsWindow(h)) return;
            if (TestGuard.OffScreen) { _pretendFront = h; return; }
            if (IsIconic(h)) ShowWindowAsync(h, SW_RESTORE);
            Injector.Nudge();
            if (SetForegroundWindow(h) && GetForegroundWindow() == h) return;
            // Windows sometimes refuses. Sharing the input state of the window in front is the documented way around that.
            var front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            var own = GetCurrentThreadId();
            var joined = front != 0 && front != own && AttachThreadInput(own, front, true);
            BringWindowToTop(h);
            SetForegroundWindow(h);
            if (joined) AttachThreadInput(own, front, false);
        }

        public static void Close(IntPtr h) { if (!Locked(h)) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); Forget(h); } }
        public static void Minimize(IntPtr h) { if (!Locked(h)) ShowWindowAsync(h, SW_MINIMIZE); }

        public static void ToggleMaximize(IntPtr h)
        {
            if (Locked(h)) return;
            ShowWindowAsync(h, IsZoomed(h) ? SW_RESTORE : SW_MAXIMIZE);
            Forget(h);
        }

        /// <summary>Windows PadLounge must leave alone: the desktop and taskbar, and in a test run every window that is not part of the test.</summary>
        static bool Locked(IntPtr h) => IsShell(h) || TestGuard.Blocks(h);

        static void Forget(IntPtr h) { lock (Zones) Zones.Remove(h); }

        // ---- Moving ----------------------------------------------------------------------------------------------

        public static bool CanResize(IntPtr h) => (GetWindowLongPtr(h, GWL_STYLE).ToInt64() & WS_THICKFRAME) != 0;

        public static void SetBounds(IntPtr h, RECT r, bool resize)
        {
            if (Locked(h)) return;
            Forget(h);
            SetWindowPos(h, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNC | (resize ? 0 : SWP_NOSIZE));
        }

        public static void Snap(IntPtr h, Direction direction)
        {
            if (Locked(h)) return;
            SnapZone zone;
            lock (Zones) if (!Zones.TryGetValue(h, out zone)) zone = SnapZone.None;
            if (IsZoomed(h)) zone = SnapZone.Maximized;
            else if (zone == SnapZone.Maximized) zone = SnapZone.None;

            var next = SnapLogic.Next(zone, direction);
            if (next == SnapZone.Minimized) { Minimize(h); return; }
            if (next == SnapZone.Maximized) { ShowWindowAsync(h, SW_MAXIMIZE); lock (Zones) Zones[h] = next; return; }

            if (IsZoomed(h)) ShowWindow(h, SW_RESTORE);
            if (next != SnapZone.None || zone != SnapZone.Maximized) Place(h, SnapLogic.Area(next, WorkArea(h)));
            lock (Zones) Zones[h] = next;
        }

        public static void Center(IntPtr h)
        {
            if (Locked(h)) return;
            if (IsZoomed(h)) ShowWindow(h, SW_RESTORE);
            GetWindowRect(h, out var r);
            var w = WorkArea(h);
            var x = w.Left + (w.Width - r.Width) / 2;
            var y = w.Top + (w.Height - r.Height) / 2;
            SetBounds(h, new RECT(x, y, x + r.Width, y + r.Height), false);
        }

        /// <summary>Moves a window to the next display, keeping its relative position and size.</summary>
        public static void MoveToDisplay(IntPtr h, int step)
        {
            var all = Displays();
            if (Locked(h) || all.Count < 2) return;
            var here = Info(MonitorFromWindow(h, 2));
            var index = all.FindIndex(m => m.Monitor.Left == here.Monitor.Left && m.Monitor.Top == here.Monitor.Top);
            var there = all[((index + step) % all.Count + all.Count) % all.Count];
            var zoomed = IsZoomed(h);
            if (zoomed) ShowWindow(h, SW_RESTORE);
            GetWindowRect(h, out var r);
            double sx = there.Work.Width / (double)here.Work.Width, sy = there.Work.Height / (double)here.Work.Height;
            var x = there.Work.Left + (int)((r.Left - here.Work.Left) * sx);
            var y = there.Work.Top + (int)((r.Top - here.Work.Top) * sy);
            SetBounds(h, new RECT(x, y, x + (int)(r.Width * sx), y + (int)(r.Height * sy)), CanResize(h));
            if (zoomed) ShowWindowAsync(h, SW_MAXIMIZE);
        }

        // Windows 10 and 11 draw an invisible resize border around windows. Allow for it so snapped edges meet exactly.
        static void Place(IntPtr h, RECT target)
        {
            if (!CanResize(h)) { Center(h); return; }
            GetWindowRect(h, out var outer);
            if (DwmGetWindowAttribute(h, 9, out RECT inner, Marshal.SizeOf(typeof(RECT))) == 0)
                target = new RECT(target.Left - (inner.Left - outer.Left), target.Top - (inner.Top - outer.Top),
                    target.Right + (outer.Right - inner.Right), target.Bottom + (outer.Bottom - inner.Bottom));
            SetWindowPos(h, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNC);
        }

        // ---- Displays --------------------------------------------------------------------------------------------

        public static MONITORINFO Info(IntPtr monitor)
        {
            var info = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(monitor, ref info);
            return info;
        }

        public static RECT WorkArea(IntPtr h) => Info(MonitorFromWindow(h, 2)).Work;

        /// <summary>All displays, the primary one first and then left to right.</summary>
        public static List<MONITORINFO> Displays()
        {
            var list = new List<MONITORINFO>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref RECT _, IntPtr _) => { list.Add(Info(m)); return true; }, IntPtr.Zero);
            list.Sort((a, b) =>
            {
                var primary = (b.Flags & 1).CompareTo(a.Flags & 1);
                return primary != 0 ? primary : a.Monitor.Left.CompareTo(b.Monitor.Left);
            });
            return list;
        }
    }
}
