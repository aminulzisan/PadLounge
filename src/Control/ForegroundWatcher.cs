using System;
using System.Collections.Generic;
using static PadLounge.Control.Native;

namespace PadLounge.Control
{
    internal enum PadMode { Launcher, Desktop, Game }

    /// <summary>
    /// Decides who the controller belongs to right now: PadLounge's own screens, the desktop, or a game.
    /// Called on every poll, so results are cached until the foreground window changes.
    /// </summary>
    internal sealed class ForegroundWatcher
    {
        readonly Func<string, IntPtr, PadMode?> _ruleFor;
        readonly HashSet<uint> _warned = new();
        IntPtr _window;
        PadMode _mode = PadMode.Desktop;
        long _nextCheck;

        /// <summary>Set by the UI thread.</summary>
        public volatile bool OwnInput;
        public IntPtr HomeWindow;

        /// <summary>Raised once per program that PadLounge cannot control because it runs as administrator.</summary>
        public event Action<string> Blocked;

        /// <param name="ruleFor">Returns the mode for a process path and window, or null to decide automatically.</param>
        public ForegroundWatcher(Func<string, IntPtr, PadMode?> ruleFor) => _ruleFor = ruleFor;

        public string ProcessPath { get; private set; } = "";
        public IntPtr Window => _window;

        /// <summary>The last window that was not part of PadLounge or the Windows shell.</summary>
        public IntPtr LastAppWindow { get; private set; }

        public void Invalidate() => _nextCheck = 0;

        public PadMode Evaluate(long now)
        {
            var h = WindowManager.Front;
            if (h != IntPtr.Zero && (h != _window || now >= _nextCheck))
            {
                _nextCheck = now + 1000;
                Inspect(h);
            }
            if (OwnInput || (HomeWindow != IntPtr.Zero && h == HomeWindow)) return PadMode.Launcher;
            return _mode;
        }

        void Inspect(IntPtr h)
        {
            var changed = h != _window;
            _window = h;
            GetWindowThreadProcessId(h, out var pid);
            if (changed) ProcessPath = WindowManager.ProcessPath(pid);
            if (WindowManager.IsOwn(h) || WindowManager.IsShell(h)) { _mode = PadMode.Desktop; return; }

            LastAppWindow = h;
            _mode = _ruleFor(ProcessPath, h) ?? (IsExclusiveFullScreen() ? PadMode.Game : PadMode.Desktop);

            if (changed && _mode == PadMode.Desktop && !SystemActions.IsAdministrator && WindowManager.IsElevated(pid) && _warned.Add(pid))
                Blocked?.Invoke(WindowManager.Title(h));
        }

        static bool IsExclusiveFullScreen() => SHQueryUserNotificationState(out var state) == 0 && state == 3;
    }
}
