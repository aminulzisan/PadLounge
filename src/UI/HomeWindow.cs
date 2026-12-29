using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PadLounge.Control;
using PadLounge.Core;
using PadLounge.Input;
using PadLounge.Library;
using Key = System.Windows.Input.Key;
using Cursors = System.Windows.Input.Cursors;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace PadLounge.UI
{
    /// <summary>A full page or a panel inside the main window.</summary>
    internal abstract class Screen : Grid
    {
        protected readonly LoungeApp App;
        protected HomeWindow Shell => App.Home;
        protected Screen(LoungeApp app) { App = app; Background = Theme.Clear; }

        public virtual (PadButton, string)[] Hints => new[] { (PadButton.A, "Select"), (PadButton.B, "Back") };
        /// <summary>Returns false if the button means nothing here, so the window can use it.</summary>
        public abstract bool OnPad(PadButton b, bool repeat);
        public virtual void OnRelease(PadButton b) { }
        /// <summary>Typing on a real keyboard. Null for a backspace.</summary>
        public virtual bool OnText(string text) => false;
        public virtual void Shown() { }
        public virtual void Hidden() { }
        /// <summary>Right after the start-up screen: the page puts itself together.</summary>
        public virtual void Arrive() { }
        /// <summary>A game or app is starting from this page, or the start screen went away again.</summary>
        public virtual void Launching(bool on) { }
        /// <summary>For panels: how they go away. Calls back when nothing is left to see.</summary>
        public virtual void Leave(Action done) => this.Zoom(1, 0.97, 0, 200, done);
        /// <summary>For panels: everything but the artwork makes room for it.</summary>
        public virtual bool Immersive => false;
        /// <summary>The library or what is running changed.</summary>
        public virtual void Refresh() { }
        /// <summary>What is selected, in words. Read by the automated tests.</summary>
        public virtual string Focused => "";
        /// <summary>For panels: whether the page behind is darkened.</summary>
        public virtual bool Dims => true;
        /// <summary>How strongly the game artwork shows behind this page.</summary>
        public virtual double BackdropStrength => 0;
    }

    /// <summary>
    /// What stands behind every page: the selected game's artwork, sharp and full screen. Apps have none, so the last game's
    /// picture stays behind them, a little darker. Only the edges that carry text are shaded.
    /// </summary>
    internal sealed class Backdrop : Grid
    {
        readonly ArtService _art;
        readonly Func<string> _lastGame;
        readonly Image[] _layers = { new(), new() };
        readonly Grid _pictures = new();
        readonly ScaleTransform _push = new(1, 1);
        readonly Border _extra = new() { Background = Theme.Solid(0x05070B), Opacity = 0 };     // more shade for bright pictures
        readonly DispatcherTimer _delay;
        int _front, _direction;
        double _light;
        LibraryItem _item;
        string _shown;

        /// <param name="lastGame">The artwork to begin with when the first thing selected has none.</param>
        public Backdrop(ArtService art, Func<string> lastGame)
        {
            _art = art; _lastGame = lastGame;
            var plain = new LinearGradientBrush(At(0), At(1), new Point(0.5, 0), new Point(0.5, 1));
            plain.Freeze();
            Background = plain;
            foreach (var layer in _layers)
            {
                layer.Stretch = Stretch.UniformToFill;
                layer.HorizontalAlignment = HorizontalAlignment.Center;
                layer.VerticalAlignment = VerticalAlignment.Center;
                layer.Opacity = 0;
                layer.RenderTransformOrigin = new Point(0.5, 0.5);
                RenderOptions.SetBitmapScalingMode(layer, BitmapScalingMode.HighQuality);
                _pictures.Children.Add(layer);
            }
            _pictures.Children.Add(_extra);
            _pictures.Children.Add(new Border { Background = Shade(0.62, new Point(0, 0.5), new Point(0.56, 0.5)) });
            _pictures.Children.Add(new Border { Background = Shade(0.62, new Point(0.5, 0), new Point(0.5, 0.36)) });
            _pictures.Children.Add(new Border { Background = Shade(0.80, new Point(0.5, 1), new Point(0.5, 0.5)) });
            _pictures.RenderTransform = _push;
            _pictures.RenderTransformOrigin = new Point(0.5, 0.5);
            Children.Add(_pictures);
            ClipToBounds = true;

            _delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(190) };
            _delay.Tick += (_, _) => { _delay.Stop(); Load(); };
        }

        /// <summary>The colour of the plain background at a height from 0, the top, to 1.</summary>
        public static Color At(double y) => Color.FromRgb((byte)(0x15 - 0x0E * y), (byte)(0x19 - 0x10 * y), (byte)(0x22 - 0x14 * y));

        /// <summary>Dark at the edge, clear further in, along a curve rather than a straight ramp so no line shows where it ends.</summary>
        static Brush Shade(double strength, Point start, Point end)
        {
            var b = new LinearGradientBrush { StartPoint = start, EndPoint = end };
            for (int i = 0; i <= 10; i++)
            {
                var x = i / 10.0;
                b.GradientStops.Add(new GradientStop(Theme.Alpha(Theme.InkColor, strength * (1 - x) * (1 - x) * (1 + 2 * x)), x));
            }
            b.Freeze();
            return b;
        }

        public void Strength(double value, int ms = 380) => _pictures.Fade(value, ms);

        /// <summary>The camera moves slowly into the picture while a game loads.</summary>
        public void Push(bool on)
        {
            if (Theme.ReduceMotion) return;
            _push.To(ScaleTransform.ScaleXProperty, on ? 1.1 : 1, on ? 14000 : 600);
            _push.To(ScaleTransform.ScaleYProperty, on ? 1.1 : 1, on ? 14000 : 600);
        }

        /// <summary>Waits for the selection to settle before loading a large picture. The direction is the way the row moved.</summary>
        public void Set(LibraryItem item, int direction = 0) { _item = item; _direction = direction; _delay.Stop(); _delay.Start(); }

        void Load()
        {
            var item = _item;
            // A game without a picture of its own gets a plain background rather than another game's.
            var borrowed = item?.Hero == null && item?.Kind != ItemKind.Game;
            var file = borrowed ? _shown ?? _lastGame() : item.Hero;
            if (file == null) { Show(null, null); return; }
            if (file == _shown) { Tone(borrowed); return; }
            _art.GetFile(file, 0, a => { if (_item != item) return; _light = a?.Light ?? 0; Show(a, file); Tone(borrowed); });
        }

        /// <summary>Mid-bright pictures are left alone; only a really bright one is toned down enough for white text.</summary>
        void Tone(bool borrowed) => _extra.Fade(MathX.Clamp((_light - 0.30) * 0.9, 0, 0.5) + (borrowed ? 0.3 : 0), 620);

        void Show(Art art, string key)
        {
            if (key == _shown) return;
            _shown = key;
            _layers[_front].Fade(0, 620);
            _front = 1 - _front;
            var layer = _layers[_front];
            layer.Source = art?.Image;
            if (art == null) return;
            var zoom = new ScaleTransform(1.07, 1.07);
            var slide = new TranslateTransform(_direction * 34, 0);
            layer.RenderTransform = new TransformGroup { Children = { zoom, slide } };
            layer.Fade(1, 620);
            zoom.Glide(ScaleTransform.ScaleXProperty, 1.02, 2600);
            zoom.Glide(ScaleTransform.ScaleYProperty, 1.02, 2600);
            slide.Glide(TranslateTransform.XProperty, 0, 1500);
        }
    }

    /// <summary>The full-screen window that holds every PadLounge page.</summary>
    internal sealed class HomeWindow : Window
    {
        readonly LoungeApp _app;
        readonly Grid _pages = new(), _modalLayer = new();
        readonly Border _dim = new() { Background = Theme.Solid(0x05070B, 0.66), Opacity = 0, IsHitTestVisible = false };
        readonly List<Screen> _history = new();
        readonly List<Screen> _modals = new();
        readonly StatusLine _status;
        readonly HintBar _menuHint;
        readonly Grid _strip = new() { Height = 58, VerticalAlignment = VerticalAlignment.Bottom, Background = Theme.Solid(0x05070B, 0.94) };
        readonly DispatcherTimer _tick;
        Point _mouse;
        bool _reallyClose;

        public readonly Backdrop Backdrop;
        public readonly Stage Stage;
        public readonly HintBar HintLine;
        public IntPtr Handle { get; private set; }
        public Screen Page => _history.Count > 0 ? _history[_history.Count - 1] : null;
        public Screen Modal => _modals.Count > 0 ? _modals[_modals.Count - 1] : null;
        public Screen Front => Modal ?? Page;

        public HomeWindow(LoungeApp app)
        {
            _app = app;
            Title = "PadLounge";
            ShowActivated = ShowInTaskbar = !TestGuard.OffScreen;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Background = Theme.Ink;
            FontFamily = Theme.Body;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Cursor = Cursors.None;

            Backdrop = new Backdrop(app.Art, () => app.Library.All(ItemKind.Game).Where(i => i.Hero != null).OrderByDescending(i => i.LastPlayed).FirstOrDefault()?.Hero);
            HintLine = new HintBar(b => OnPad(new PadEvent(PadEventKind.Press, b)));
            _menuHint = new HintBar(_ => _app.ToggleControlCenter());
            _status = new StatusLine(app, 25).At(0, 10, 32, 0, HorizontalAlignment.Right);
            _strip.Children.Add(_menuHint.At(36, v: VerticalAlignment.Center));
            _strip.Children.Add(HintLine.At(0, 0, 36, 0, HorizontalAlignment.Right, VerticalAlignment.Center));
            var root = new Grid();
            root.Children.Add(_pages);
            root.Children.Add(_status);
            root.Children.Add(_strip);
            root.Children.Add(_dim);
            root.Children.Add(_modalLayer);
            Stage = new Stage(root);
            var all = new Grid();
            all.Children.Add(Backdrop);
            all.Children.Add(Stage);
            Content = all;

            _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _tick.Tick += (_, _) => UpdateStatus();
            Glyphs.Changed += UpdateStatus;
            Activated += (_, _) => { UpdateStatus(); _tick.Start(); _app.HomeActivated(); };
            Deactivated += (_, _) => _tick.Stop();
            MouseMove += (_, e) =>
            {
                // Windows sends a move when content changes under a still pointer, so check it really moved.
                var p = e.GetPosition(this);
                if ((p - _mouse).Length < 3) return;
                _mouse = p;
                Cursor = Cursors.Arrow;
            };
            MouseRightButtonUp += (_, _) => OnPad(new PadEvent(PadEventKind.Press, PadButton.B));
            PreviewKeyDown += OnKey;
            TextInput += (_, e) => { if (e.Text.Length > 0 && !char.IsControl(e.Text[0]) && Front?.OnText(e.Text) == true) e.Handled = true; };
            Loaded += (_, _) => Intro();
            Closing += (_, e) => { if (!_reallyClose) { e.Cancel = true; Minimize(); } };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Handle = new WindowInteropHelper(this).Handle;
            Place();
        }

        /// <summary>Covers the chosen display exactly, in real pixels.</summary>
        public void Place()
        {
            var o = _app.Options;
            if (TestGuard.OffScreen)
            {
                Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, new IntPtr(Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64() | (long)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)));
                Native.SetWindowPos(Handle, IntPtr.Zero, -8000, 0, o.WindowWidth > 0 ? o.WindowWidth : 1920, o.WindowHeight > 0 ? o.WindowHeight : 1080, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                return;
            }
            if (o.WindowWidth > 0) { Native.SetWindowPos(Handle, IntPtr.Zero, 40, 40, o.WindowWidth, o.WindowHeight, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); return; }
            var displays = WindowManager.Displays();
            var r = displays[_app.Settings.Display < displays.Count ? _app.Settings.Display : 0].Monitor;
            Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        public void Minimize()
        {
            if (TestGuard.OffScreen) WindowManager.Focus(Native.GetDesktopWindow()); else WindowState = WindowState.Minimized;
        }

        public void CloseForGood() { _reallyClose = true; Close(); }

        // ---- Pages and panels ------------------------------------------------------------------------------------

        public void Open(Screen page)
        {
            var old = Page;
            old?.Hidden();
            _history.Add(page);
            _pages.Children.Add(page);
            if (old != null) Leave(old, 1.05, false);
            Present(page, old == null ? 1 : 0.95);
        }

        /// <summary>Going deeper, the new page comes up from behind while the old one passes the viewer; going back is the reverse.</summary>
        void Present(Screen page, double from)
        {
            page.Visibility = Visibility.Visible;
            page.IsHitTestVisible = true;
            Backdrop.Strength(page.BackdropStrength);
            if (from != 1) { page.Jump(OpacityProperty, 0); page.Zoom(from, 1, 1, 460); }
            page.Shown();
            UpdateHints();
        }

        void Leave(Screen page, double to, bool remove)
        {
            page.IsHitTestVisible = false;
            page.Zoom(1, to, 0, 240, () =>
            {
                if (remove) _pages.Children.Remove(page);
                else if (Page != page) page.Visibility = Visibility.Collapsed;
            });
        }

        public void Back()
        {
            if (Modal != null) { CloseModal(); return; }
            if (_history.Count <= 1) { Sfx.Edge(); return; }
            var gone = Page;
            gone.Hidden();
            _history.RemoveAt(_history.Count - 1);
            Leave(gone, 0.95, true);
            Sfx.Back();
            Present(Page, 1.05);
        }

        public void GoToFirstPage()
        {
            while (Modal != null) Remove(Modal, true);
            if (_history.Count <= 1) return;
            while (_history.Count > 1) { Page.Hidden(); _pages.Children.Remove(Page); _history.RemoveAt(_history.Count - 1); }
            Present(Page, 1.05);
        }

        public void OpenModal(Screen modal)
        {
            if (Modal != null) Modal.Visibility = Visibility.Collapsed;
            _modals.Add(modal);
            _modalLayer.Children.Add(modal);
            if (modal.Immersive) Immerse(true);
            _dim.Fade(modal.Dims ? 1 : 0, 220);
            Sfx.Open();
            modal.Shown();
            UpdateHints();
        }

        public void CloseModal() => Remove(Modal, false);
        public void CloseModal(Screen which, bool quiet = false) { if (Modal == which) Remove(which, quiet); }

        void Remove(Screen gone, bool quiet)
        {
            if (gone == null) return;
            gone.Hidden();
            _modals.Remove(gone);
            gone.IsHitTestVisible = false;
            if (gone.IsVisible) gone.Leave(() => _modalLayer.Children.Remove(gone)); else _modalLayer.Children.Remove(gone);
            if (gone.Immersive && Modal?.Immersive != true) Immerse(false);
            if (Modal != null) Modal.Visibility = Visibility.Visible;
            _dim.Fade(Modal?.Dims == true ? 1 : 0, 220);
            if (!quiet) Sfx.Back();
            UpdateHints();
        }

        /// <summary>Clears the page away so only the artwork is left, for a game that is starting.</summary>
        void Immerse(bool on)
        {
            _status.Fade(on ? 0 : 1, 300);
            _strip.Fade(on ? 0 : 1, 300);
            Backdrop.Push(on);
            Backdrop.Strength(on ? 1 : Page?.BackdropStrength ?? 1);
            Page?.Launching(on);
            if (on) Page?.Zoom(1, 1.1, 0, 520); else Page?.Zoom(1.05, 1, 1, 460);
        }

        /// <summary>The button hints, for a start screen that has been waiting a while.</summary>
        public void ShowStrip() => _strip.Fade(1, 400);

        /// <summary>Coming back from a game: the page settles into place instead of just being there.</summary>
        public void Return()
        {
            if (Page == null || Modal != null) return;
            Page.Jump(OpacityProperty, 0);
            Page.Zoom(1.06, 1, 1, 520);
        }

        /// <summary>The name on black, then the page builds itself behind it.</summary>
        void Intro()
        {
            if (Theme.ReduceMotion) return;
            var name = Ui.Text("PadLounge", 76, null, true, true).At(h: HorizontalAlignment.Center, v: VerticalAlignment.Center);
            var curtain = new Grid { Background = Theme.Solid(0x05070B), IsHitTestVisible = false };
            curtain.Children.Add(name);
            ((Panel)Stage.Child).Children.Add(curtain);
            name.Jump(OpacityProperty, 0);
            name.Zoom(0.92, 1, 1, 700);
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
            wait.Tick += (_, _) =>
            {
                wait.Stop();
                name.Zoom(1, 1.12, 0, 380);
                curtain.Fade(0, 560, () => ((Panel)Stage.Child).Children.Remove(curtain));
                Page?.Arrive();
            };
            wait.Start();
        }

        public void UpdateHints()
        {
            HintLine.Set(Front?.Hints ?? new (PadButton, string)[0]);
            _menuHint.Set((PadButton.Guide, "Menu"));
            _strip.Visibility = Front?.Hints.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Panel.SetZIndex(_strip, Modal == null ? 0 : 1);
        }

        public void RefreshPages() { foreach (var s in _history.Concat(_modals).ToList()) s.Refresh(); }

        // ---- Input -----------------------------------------------------------------------------------------------

        public void OnPad(PadEvent e)
        {
            Cursor = Cursors.None;
            var b = e.Button.AsDirection();
            if (e.Kind == PadEventKind.Release) { Front?.OnRelease(b); return; }
            if (e.Kind is not (PadEventKind.Press or PadEventKind.Repeat)) return;
            var repeat = e.Kind == PadEventKind.Repeat;
            if (Front == null || Front.OnPad(b, repeat) || repeat) return;
            if (b == PadButton.B) Back();
            else if (b == PadButton.View && Modal == null) _app.ShowSwitcher();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.F4 && e.Key == Key.System) { e.Handled = true; Minimize(); return; }
            if (key == Key.Back && Front?.OnText(null) == true) { e.Handled = true; return; }
            var b = KeyMap.ToPad(key);
            if (b == PadButton.None) return;
            e.Handled = true;
            OnPad(new PadEvent(e.IsRepeat ? PadEventKind.Repeat : PadEventKind.Press, b));
        }

        public void UpdateStatus() => _status.Update();
    }

    /// <summary>The small line in the corner: controller, network, battery and clock.</summary>
    internal sealed class StatusLine : StackPanel
    {
        readonly LoungeApp _app;
        readonly double _size;
        static volatile string _network = "";
        static bool _watching;

        public StatusLine(LoungeApp app, double size)
        {
            _app = app;
            _size = size;
            Orientation = Orientation.Horizontal;
            Height = size * 1.4;
            if (!_watching)
            {
                _watching = true;
                NetworkChange.NetworkAddressChanged += (_, _) => FindNetwork();
                System.Threading.Tasks.Task.Run(FindNetwork);
            }
            Update();
        }

        static void FindNetwork()
        {
            try
            {
                var up = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
                _network = up.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) ? Icon.Wifi : up.Count > 0 ? Icon.Ethernet : "";
            }
            catch (NetworkInformationException) { _network = ""; }
        }

        public void Update()
        {
            Children.Clear();
            var pad = _app.Input.LastState;
            if (!_app.Input.AnyConnected) Add(Ui.Text("No controller", _size * 0.86, Theme.Dim, true));
            else
            {
                Add(Ui.Glyph(Icon.Game, _size), pad.Battery >= 0 ? 0.34 : 0.9);
                if (pad.Battery >= 0) Battery(pad.Battery, pad.Charging);
            }
            if (_network.Length > 0) Add(Ui.Glyph(_network, _size * 0.86));
            var power = System.Windows.Forms.SystemInformation.PowerStatus;
            if (!_app.Options.Demo && (power.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 && power.BatteryLifePercent is >= 0 and <= 1)
            {
                var level = (int)Math.Round(power.BatteryLifePercent * 100);
                Add(Ui.Text(level + "%", _size * 0.94, null, true), 0.3);
                Battery(level, power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online);
            }
            Add(Ui.Text((_app.Options.Demo ? DateTime.Today.AddHours(20.5) : DateTime.Now).ToString("t"), _size, null, true), 0);
        }

        void Add(FrameworkElement e, double gap = 0.9) => Children.Add(e.At(0, 0, _size * gap, 0, v: VerticalAlignment.Center));

        void Battery(int level, bool charging)
        {
            double w = _size * 1.22, h = _size * 0.62, line = _size * 0.075, inset = line * 2;
            var low = level <= 15 && !charging;
            var g = new Grid { Width = w + _size * 0.13, Height = h };
            g.Children.Add(new Border { Width = w, HorizontalAlignment = HorizontalAlignment.Left, BorderBrush = Theme.Text, BorderThickness = new Thickness(line), CornerRadius = new CornerRadius(h * 0.26) });
            g.Children.Add(new Border { Width = Math.Max(2, (w - inset * 2) * level / 100), Height = h - inset * 2, CornerRadius = new CornerRadius(h * 0.1), Background = low ? Theme.Danger : charging ? Theme.Good : Theme.Text }.At(inset, v: VerticalAlignment.Center));
            g.Children.Add(new Border { Width = _size * 0.09, Height = h * 0.42, CornerRadius = new CornerRadius(0, 2, 2, 0), Background = Theme.Text, HorizontalAlignment = HorizontalAlignment.Right });
            Add(g);
        }
    }
}
