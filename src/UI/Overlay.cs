using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PadLounge.Control;
using PadLounge.Input;
using Key = System.Windows.Input.Key;

namespace PadLounge.UI
{
    /// <summary>What a real keyboard's keys mean in PadLounge's own screens.</summary>
    internal static class KeyMap
    {
        public static PadButton ToPad(Key key) => key switch
        {
            Key.Up => PadButton.Up, Key.Down => PadButton.Down, Key.Left => PadButton.Left, Key.Right => PadButton.Right,
            Key.Enter => PadButton.A, Key.Escape => PadButton.B, Key.BrowserBack => PadButton.B, Key.Apps => PadButton.Menu, Key.F10 => PadButton.Menu,
            Key.PageUp => PadButton.L1, Key.PageDown => PadButton.R1, Key.F3 => PadButton.Y, Key.Delete => PadButton.X, Key.Tab => PadButton.View,
            _ => PadButton.None,
        };
    }

    /// <summary>A borderless window above everything else, laid out on the same 1080-unit scale as the main window.</summary>
    internal abstract class Overlay : Window
    {
        protected readonly LoungeApp App;
        protected readonly Grid Root = new();
        readonly ScaleTransform _scale = new();
        readonly long _style;
        public IntPtr Handle { get; private set; }
        public bool IsOpen { get; protected set; }

        protected Overlay(LoungeApp app, bool transparent, bool takesFocus, bool clickThrough = false)
        {
            App = app;
            Title = "PadLounge";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = transparent;
            Background = transparent ? Brushes.Transparent : Theme.Panel;
            ShowInTaskbar = false;
            ShowActivated = takesFocus && !TestGuard.OffScreen;
            Focusable = takesFocus;
            Topmost = true;
            FontFamily = Theme.Body;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Root.LayoutTransform = _scale;
            Content = Root;
            _style = Native.WS_EX_TOOLWINDOW | (takesFocus && !TestGuard.OffScreen ? 0 : Native.WS_EX_NOACTIVATE) | (clickThrough ? Native.WS_EX_TRANSPARENT : 0);
            Closing += (_, e) => { if (!Application.Current.Dispatcher.HasShutdownStarted && !App.Exiting) { e.Cancel = true; } };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, new IntPtr(Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64() | (long)_style));
        }

        /// <summary>Positions the window in real pixels and scales its content for that display.</summary>
        protected void PlaceOn(Native.RECT monitor, Native.RECT bounds)
        {
            new WindowInteropHelper(this).EnsureHandle();
            if (TestGuard.OffScreen) bounds = new Native.RECT(bounds.Left - 8000, bounds.Top, bounds.Right - 8000, bounds.Bottom);
            void Set() => Native.SetWindowPos(Handle, Native.HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Width, bounds.Height, Native.SWP_NOACTIVATE);
            Set();
            Set();        // moving to a display with another scale makes WPF resize the window once
            var k = monitor.Height / 1080.0 / (Native.GetDpiForWindow(Handle) / 96.0);
            _scale.ScaleX = _scale.ScaleY = k;
        }

        /// <summary>The size of one stage unit in real pixels.</summary>
        protected static double Unit(Native.RECT monitor) => monitor.Height / 1080.0;

        protected static Native.RECT DisplayOf(IntPtr window) => WindowManager.Info(Native.MonitorFromWindow(window, 2)).Monitor;
    }

    /// <summary>An overlay that takes the controller and keyboard while it is open, and gives focus back afterwards.</summary>
    internal abstract class ActiveOverlay : Overlay
    {
        /// <summary>The window that had focus before PadLounge's overlays opened.</summary>
        protected IntPtr ReturnTo;

        protected ActiveOverlay(LoungeApp app, bool transparent) : base(app, transparent, true)
        {
            Deactivated += (_, _) => { if (IsOpen) Dismiss(false); };
            PreviewKeyDown += (_, e) =>
            {
                var b = KeyMap.ToPad(e.Key == Key.System ? e.SystemKey : e.Key);
                if (b == PadButton.None) return;
                e.Handled = true;
                OnPad(b, e.IsRepeat);
            };
            MouseRightButtonUp += (_, _) => OnPad(PadButton.B, false);
        }

        public abstract void OnPad(PadButton b, bool repeat);
        public virtual string Focused => "";
        protected virtual void Opening() { }
        protected virtual void Opened() { }
        protected virtual void Closed_() { }
        /// <summary>How it goes away. The controller and the focus are elsewhere by then.</summary>
        protected virtual void Leaving(Action done) => done();

        public void Open(IntPtr returnTo)
        {
            if (IsOpen) return;
            ReturnTo = returnTo;
            IsOpen = true;
            Opening();
            Show();
            WindowManager.Focus(Handle);
            Opened();
            App.OverlaysChanged();
            Sfx.Open();
        }

        /// <param name="restoreFocus">Goes back to the window that was in front before.</param>
        public void Dismiss(bool restoreFocus)
        {
            if (!IsOpen) return;
            IsOpen = false;
            // Give focus away before hiding, or Windows picks a window by itself.
            if (restoreFocus && ReturnTo != IntPtr.Zero) WindowManager.Focus(ReturnTo);
            Closed_();
            Leaving(() => { if (!IsOpen) Hide(); });
            App.OverlaysChanged();
        }
    }

    /// <summary>A short message that never takes focus or clicks.</summary>
    internal sealed class Toast : Overlay
    {
        readonly TextBlock _icon = Ui.Glyph("", 24), _text = Ui.Text("", 24);
        readonly Border _card;
        readonly DispatcherTimer _timer = new();

        public Toast(LoungeApp app) : base(app, true, false, true)
        {
            _text.TextWrapping = TextWrapping.Wrap;
            _text.MaxWidth = 560;
            _card = new Border
            {
                Background = Theme.Sheet, CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 15, 30, 16), MinHeight = 80,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20),
                Child = Ui.Stack(Orientation.Horizontal, new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(25), Background = Theme.Solid(0xFFFFFF, 0.13), Child = _icon, Margin = new Thickness(0, 0, 18, 0) }, _text),
            };
            Root.Children.Add(_card);
            _timer.Tick += (_, _) => { _timer.Stop(); IsOpen = false; if (_card.RenderTransform is TranslateTransform t && !t.IsFrozen) t.To(TranslateTransform.XProperty, 60, 260); _card.Fade(0, 220, () => { if (!IsOpen) Hide(); }); };
        }

        public string Message => IsOpen ? _text.Text : "";

        public void Say(string icon, string text, double seconds)
        {
            _icon.Text = icon;
            _text.Text = text;
            var monitor = DisplayOf(WindowManager.Front);
            var u = Unit(monitor);
            PlaceOn(monitor, new Native.RECT(monitor.Right - (int)(720 * u), monitor.Top + (int)(24 * u), monitor.Right - (int)(24 * u), monitor.Top + (int)(224 * u)));
            IsOpen = true;
            Show();
            _card.Enter(160, 0, 560);
            _timer.Stop();
            _timer.Interval = TimeSpan.FromSeconds(seconds);
            _timer.Start();
        }
    }

    /// <summary>What each control does while the window button is held.</summary>
    internal sealed class WindowHud : Overlay
    {
        readonly HintBar _hints = new(_ => { }, 34);
        readonly Border _card;

        public WindowHud(LoungeApp app) : base(app, true, false, true)
        {
            _card = new Border
            {
                Background = Theme.Sheet, CornerRadius = new CornerRadius(20), Padding = new Thickness(34, 18, 30, 18),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10),
                Child = _hints,
            };
            Root.Children.Add(_card);
        }

        public void Set(bool on)
        {
            if (on == IsOpen) return;
            IsOpen = on;
            if (!on) { _card.Fade(0, 120, () => { if (!IsOpen) Hide(); }); return; }
            var hints = new System.Collections.Generic.List<(PadButton, string)>
            {
                (PadButton.LeftStick, "Move"), (PadButton.RightStick, "Resize"), (PadButton.DPad, "Snap"), (PadButton.A, "Maximize"),
                (PadButton.Y, "Minimize"), (PadButton.X, "Center"), (PadButton.B, "Close"),
            };
            if (WindowManager.Displays().Count > 1) hints.Add((PadButton.R1, "Other display"));
            _hints.Set(hints.ToArray());
            var monitor = DisplayOf(WindowManager.Front);
            var u = Unit(monitor);
            PlaceOn(monitor, new Native.RECT(monitor.Left, monitor.Bottom - (int)(180 * u), monitor.Right, monitor.Bottom - (int)(60 * u)));
            Show();
            _card.Enter(0, 50, 420);
        }
    }

    /// <summary>The on-screen keyboard over other apps. It never takes focus, so what you type goes to the app underneath.</summary>
    internal sealed class KeyboardWindow : Overlay, IKeySink
    {
        const double Pad = 26, HintHeight = 58;
        readonly HintBar _hints;
        KeyboardPanel _panel;

        public KeyboardWindow(LoungeApp app) : base(app, false, false)
        {
            _hints = new HintBar(b => OnPad(b, false), 28);
            Root.Children.Add(_hints.At(0, 0, Pad - 12, 14, HorizontalAlignment.Right, VerticalAlignment.Bottom));
        }

        public string Focused => _panel == null ? "" : _panel.Page + " > " + _panel.SelectedKey;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var round = 2;
            Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);      // rounded corners on Windows 11, ignored on 10
        }

        /// <param name="field">The text box being typed into, in real pixels, when known. The keyboard keeps clear of it.</param>
        public void Open(Native.RECT? field)
        {
            var monitor = field is { } f
                ? WindowManager.Info(Native.MonitorFromPoint(new Native.POINT { X = f.Left + f.Width / 2, Y = f.Top + f.Height / 2 }, 2))
                : WindowManager.Info(Native.MonitorFromWindow(WindowManager.Front, 2));
            var u = Unit(monitor.Monitor);
            int w = (int)((KeyboardPanel.PanelWidth + Pad * 2) * u), h = (int)((KeyboardPanel.PanelHeight + Pad + HintHeight) * u), gap = (int)(18 * u);
            var x = monitor.Work.Left + (monitor.Work.Width - w) / 2;
            var bottom = monitor.Work.Bottom - h - gap;
            var y = field is { } r && r.Bottom > bottom - gap && r.Top > monitor.Work.Top + h + gap * 2 ? monitor.Work.Top + gap : bottom;

            if (_panel != null) Root.Children.Remove(_panel);
            _panel = new KeyboardPanel(this, App.Settings.KeyboardLayout, true);
            Root.Children.Add(_panel.At(Pad, Pad));
            _hints.Set((PadButton.A, "Type"), (PadButton.X, "Delete"), (PadButton.Y, "Space"), (PadButton.L2, "Shift"), (PadButton.R2, "Enter"), (PadButton.View, "Symbols"), (PadButton.B, "Close"));
            PlaceOn(monitor.Monitor, new Native.RECT(x, y, x + w, y + h));
            if (IsOpen) return;
            IsOpen = true;
            Show();
            _panel.Enter(0, 46, 460);
            _hints.Enter(0, 30, 460, 60);
            Sfx.Open();
            App.OverlaysChanged();
        }

        public void CloseKeyboard()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Hide();
            App.OverlaysChanged();
        }

        public void OnPad(PadButton b, bool repeat)
        {
            if (_panel != null && !_panel.OnPad(b, repeat) && b == PadButton.B && !repeat) { Sfx.Back(); CloseKeyboard(); }
        }

        void IKeySink.Type(string text) => Injector.Text(text);
        void IKeySink.Backspace() => Injector.Tap(Vk.Back);
        void IKeySink.Enter(bool done) { Injector.Tap(Vk.Enter); if (done) CloseKeyboard(); }
        void IKeySink.MoveCaret(int step) => Injector.Tap(step < 0 ? Vk.Left : Vk.Right);
        void IKeySink.Command(ushort vk, ushort[] modifiers) => Injector.Tap(vk, modifiers);
    }
}
