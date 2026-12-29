using System;
using System.Collections.Generic;
using PadLounge.Core;
using PadLounge.Input;
using static PadLounge.Control.Native;

namespace PadLounge.Control
{
    /// <summary>
    /// Desktop mode: the left stick is the mouse, the right stick scrolls, buttons run their mapped action,
    /// and holding the window button turns the sticks and D-pad into window controls. Runs on the input thread.
    /// </summary>
    internal sealed class DesktopDriver
    {
        readonly Settings _settings;
        readonly HashSet<PadButton> _pressed = new();
        readonly HashSet<MouseKey> _mouseDown = new();
        bool _windowLayer, _precision;
        double _x, _y, _wheelX, _wheelY;
        int _touchId = -1, _touchX, _touchY;

        IntPtr _target;
        double _left, _top, _width, _height;

        public event Action KeyboardRequested, SwitcherRequested, HomeRequested, Clicked;
        public event Action<bool> WindowLayerChanged;

        public DesktopDriver(Settings settings) => _settings = settings;

        public void Process(PadFrame frame)
        {
            foreach (var e in frame.Events)
            {
                if (e.Kind == PadEventKind.Press) { _pressed.Add(e.Button); Press(e.Button); }
                else if (e.Kind == PadEventKind.Repeat && _pressed.Contains(e.Button)) Repeat(e.Button);
                else if (e.Kind == PadEventKind.Release && _pressed.Remove(e.Button)) Release(e.Button);
            }

            var s = frame.State;
            float lx = s.LX, ly = s.LY, rx = s.RX, ry = s.RY;
            var dead = _settings.DeadZone / 100f;
            Sticks.ApplyDeadZone(ref lx, ref ly, dead);
            Sticks.ApplyDeadZone(ref rx, ref ry, dead);
            Sticks.ApplyCurve(ref lx, ref ly, 2.1f);
            Sticks.ApplyCurve(ref rx, ref ry, 1.8f);

            if (_windowLayer) DriveWindow(lx, ly, rx, ry, frame.Dt);
            else
            {
                MoveCursor(lx, ly, frame.Dt);
                Scroll(rx, ry, frame.Dt);
                DriveTouchpad(s);
            }
        }

        /// <summary>While the on-screen keyboard has the buttons, the right stick still moves the mouse and pressing it clicks.</summary>
        public void ProcessPointer(PadFrame frame)
        {
            foreach (var e in frame.Events)
                if (e.Button == PadButton.R3 && (e.Kind == PadEventKind.Press || e.Kind == PadEventKind.Release)) SetMouse(MouseKey.Left, e.Kind == PadEventKind.Press);
            float x = frame.State.RX, y = frame.State.RY;
            Sticks.ApplyDeadZone(ref x, ref y, _settings.DeadZone / 100f);
            Sticks.ApplyCurve(ref x, ref y, 2.1f);
            MoveCursor(x, y, frame.Dt);
        }

        /// <summary>Lets go of everything held. Called whenever control passes to a game or to PadLounge's own screens.</summary>
        public void ReleaseAll()
        {
            foreach (var key in new List<MouseKey>(_mouseDown)) SetMouse(key, false);
            _pressed.Clear();
            _precision = false;
            _touchId = -1;
            SetWindowLayer(false);
        }

        // ---- Buttons ---------------------------------------------------------------------------------------------

        void Press(PadButton b)
        {
            if (_windowLayer) { WindowButton(b); return; }
            switch (b)
            {
                case PadButton.Up: Injector.Tap(Vk.Up); return;
                case PadButton.Down: Injector.Tap(Vk.Down); return;
                case PadButton.Left: Injector.Tap(Vk.Left); return;
                case PadButton.Right: Injector.Tap(Vk.Right); return;
            }
            Begin(_settings.ActionFor(b));
        }

        void Repeat(PadButton b)
        {
            if (b is PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right)
            {
                if (!_windowLayer) Press(b);
                return;
            }
            if (_windowLayer) return;
            var action = _settings.ActionFor(b);
            if (action is PadAction.Backspace or PadAction.Delete or PadAction.PageUp or PadAction.PageDown
                or PadAction.VolumeUp or PadAction.VolumeDown or PadAction.Undo or PadAction.Space or PadAction.Tab) Begin(action);
        }

        void Release(PadButton b)
        {
            switch (_settings.ActionFor(b))
            {
                case PadAction.LeftClick: if (SetMouse(MouseKey.Left, false)) Clicked?.Invoke(); break;
                case PadAction.RightClick: SetMouse(MouseKey.Right, false); break;
                case PadAction.MiddleClick: SetMouse(MouseKey.Middle, false); break;
                case PadAction.PrecisionCursor: _precision = false; break;
                case PadAction.WindowControl: SetWindowLayer(false); break;
            }
        }

        void Begin(PadAction action)
        {
            switch (action)
            {
                case PadAction.LeftClick: SetMouse(MouseKey.Left, true); break;
                case PadAction.RightClick: SetMouse(MouseKey.Right, true); break;
                case PadAction.MiddleClick: SetMouse(MouseKey.Middle, true); break;
                case PadAction.PrecisionCursor: _precision = true; break;
                case PadAction.WindowControl: SetWindowLayer(true); break;
                case PadAction.Keyboard: KeyboardRequested?.Invoke(); break;
                case PadAction.SwitchApps: SwitcherRequested?.Invoke(); break;
                case PadAction.OpenHome: HomeRequested?.Invoke(); break;
                case PadAction.Escape: Injector.Tap(Vk.Escape); break;
                case PadAction.Enter: Injector.Tap(Vk.Enter); break;
                case PadAction.Tab: Injector.Tap(Vk.Tab); break;
                case PadAction.Space: Injector.Tap(Vk.Space); break;
                case PadAction.Backspace: Injector.Tap(Vk.Back); break;
                case PadAction.Delete: Injector.Tap(Vk.Delete); break;
                case PadAction.StartMenu: Injector.Tap(Vk.LWin); break;
                case PadAction.TaskView: Injector.Tap(Vk.Tab, Vk.LWin); break;
                case PadAction.Back: Injector.Tap(Vk.BrowserBack); break;
                case PadAction.Forward: Injector.Tap(Vk.BrowserForward); break;
                case PadAction.NextTab: Injector.Tap(Vk.Tab, Vk.Ctrl); break;
                case PadAction.PreviousTab: Injector.Tap(Vk.Tab, Vk.Ctrl, Vk.Shift); break;
                case PadAction.PageUp: Injector.Tap(Vk.PageUp); break;
                case PadAction.PageDown: Injector.Tap(Vk.PageDown); break;
                case PadAction.Copy: Injector.Tap('C', Vk.Ctrl); break;
                case PadAction.Paste: Injector.Tap('V', Vk.Ctrl); break;
                case PadAction.Undo: Injector.Tap('Z', Vk.Ctrl); break;
                case PadAction.PlayPause: Injector.Tap(Vk.PlayPause); break;
                case PadAction.VolumeUp: Injector.Tap(Vk.VolumeUp); break;
                case PadAction.VolumeDown: Injector.Tap(Vk.VolumeDown); break;
                case PadAction.Screenshot: Injector.Tap(Vk.PrintScreen, Vk.LWin); break;
            }
        }

        bool SetMouse(MouseKey key, bool down)
        {
            if (down ? !_mouseDown.Add(key) : !_mouseDown.Remove(key)) return false;
            Injector.Button(key, down);
            return true;
        }

        // ---- Cursor and scrolling --------------------------------------------------------------------------------

        void MoveCursor(float x, float y, float dt)
        {
            if (x == 0 && y == 0) return;
            var actual = Injector.Cursor;
            // Keep fractions of a pixel between polls, unless a real mouse moved the cursor meanwhile.
            if (Math.Abs(actual.X - _x) > 2 || Math.Abs(actual.Y - _y) > 2) { _x = actual.X; _y = actual.Y; }

            var screen = WindowManager.Info(MonitorFromPoint(actual, 2)).Monitor;
            var speed = screen.Height * (0.55 + _settings.CursorSpeed * 0.26) * (_precision ? 0.22 : 1);
            _x += x * speed * dt;
            _y -= y * speed * dt;
            ClampToDisplays(ref _x, ref _y, screen);
            Injector.MoveTo((int)Math.Round(_x), (int)Math.Round(_y));
        }

        static void ClampToDisplays(ref double x, ref double y, RECT current)
        {
            var p = new POINT { X = (int)Math.Round(x), Y = (int)Math.Round(y) };
            if (MonitorFromPoint(p, 0) != IntPtr.Zero) return;
            x = MathX.Clamp(x, current.Left, current.Right - 1);
            y = MathX.Clamp(y, current.Top, current.Bottom - 1);
        }

        void Scroll(float x, float y, float dt)
        {
            const int Step = 30;                 // a quarter notch, for smooth scrolling
            var speed = 700 + _settings.ScrollSpeed * 560;
            _wheelY = y == 0 ? 0 : _wheelY + y * speed * dt;
            _wheelX = x == 0 ? 0 : _wheelX + x * speed * dt;
            Flush(ref _wheelY, false);
            Flush(ref _wheelX, true);

            static void Flush(ref double amount, bool horizontal)
            {
                var steps = (int)(amount / Step);
                if (steps == 0) return;
                amount -= steps * Step;
                Injector.Wheel(steps * Step, horizontal);
            }
        }

        void DriveTouchpad(in PadState s)
        {
            if (!_settings.TouchpadCursor || !s.TouchActive) { _touchId = -1; return; }
            if (s.TouchId == _touchId)
            {
                int dx = s.TouchX - _touchX, dy = s.TouchY - _touchY;
                if (dx != 0 || dy != 0)
                {
                    var p = Injector.Cursor;
                    if (Math.Abs(p.X - _x) > 2 || Math.Abs(p.Y - _y) > 2) { _x = p.X; _y = p.Y; }
                    var gain = (0.5 + _settings.CursorSpeed * 0.16) * (_precision ? 0.3 : 1);
                    _x += dx * gain;
                    _y += dy * gain;
                    ClampToDisplays(ref _x, ref _y, WindowManager.Info(MonitorFromPoint(p, 2)).Monitor);
                    Injector.MoveTo((int)Math.Round(_x), (int)Math.Round(_y));
                }
            }
            _touchId = s.TouchId; _touchX = s.TouchX; _touchY = s.TouchY;
        }

        // ---- Window layer ----------------------------------------------------------------------------------------

        void SetWindowLayer(bool on)
        {
            if (_windowLayer == on) return;
            _windowLayer = on;
            _target = IntPtr.Zero;
            WindowLayerChanged?.Invoke(on);
        }

        static IntPtr Foreground()
        {
            var h = WindowManager.Front;
            return WindowManager.IsShell(h) || WindowManager.IsOwn(h) || TestGuard.Blocks(h) ? IntPtr.Zero : h;
        }

        void WindowButton(PadButton b)
        {
            var h = Foreground();
            if (h == IntPtr.Zero) return;
            _target = IntPtr.Zero;               // re-read the bounds after any jump
            switch (b)
            {
                case PadButton.Up: WindowManager.Snap(h, Direction.Up); break;
                case PadButton.Down: WindowManager.Snap(h, Direction.Down); break;
                case PadButton.Left: WindowManager.Snap(h, Direction.Left); break;
                case PadButton.Right: WindowManager.Snap(h, Direction.Right); break;
                case PadButton.A: WindowManager.ToggleMaximize(h); break;
                case PadButton.B: WindowManager.Close(h); break;
                case PadButton.X: WindowManager.Center(h); break;
                case PadButton.Y: WindowManager.Minimize(h); break;
                case PadButton.L1: WindowManager.MoveToDisplay(h, -1); break;
                case PadButton.R1: WindowManager.MoveToDisplay(h, 1); break;
            }
        }

        void DriveWindow(float mx, float my, float sx, float sy, float dt)
        {
            if (mx == 0 && my == 0 && sx == 0 && sy == 0) { _target = IntPtr.Zero; return; }
            var h = Foreground();
            if (h == IntPtr.Zero) return;
            if (h != _target)
            {
                if (IsZoomed(h)) ShowWindow(h, SW_RESTORE);
                GetWindowRect(h, out var r);
                _target = h; _left = r.Left; _top = r.Top; _width = r.Width; _height = r.Height;
            }
            var screen = WindowManager.Info(MonitorFromWindow(h, 2)).Monitor;
            var speed = screen.Height * 1.5 * dt;
            var resize = (sx != 0 || sy != 0) && WindowManager.CanResize(h);
            _left += mx * speed;
            _top -= my * speed;
            if (resize)
            {
                _width = MathX.Clamp(_width + sx * speed, 320, screen.Width * 1.05);
                _height = MathX.Clamp(_height - sy * speed, 200, screen.Height * 1.05);
            }
            // Always keep enough of the window on screen to grab it again.
            int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
            _left = MathX.Clamp(_left, vx - _width + 160, vx + vw - 160);
            _top = MathX.Clamp(_top, vy, vy + vh - 100);
            WindowManager.SetBounds(h, new RECT((int)_left, (int)_top, (int)(_left + _width), (int)(_top + _height)), resize);
        }
    }
}
