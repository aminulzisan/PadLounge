using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PadLounge.Control;
using PadLounge.Input;
using PadLounge.Library;
using Symbols = PadLounge.UI.Icon;

namespace PadLounge.UI
{
    /// <summary>The strip along the bottom that opens over any game or app with the Guide button.</summary>
    internal sealed class ControlCenter : ActiveOverlay
    {
        sealed class Tool
        {
            public string Icon, Label;
            public Action Invoke;
            public Func<int> Get;             // a level from 0 to 100, changed with up and down
            public Action<int> Set;
            public int Step = 5;
            public Func<string> Value;
            public string ActionLabel = "Select";
            public bool Media;
            public Grid Element;
            public TextBlock Glyph;
            public readonly SolidColorBrush Face = new(Rest), Ink = new(Colors.White);
            public readonly ScaleTransform Scale = new(1, 1);
        }

        const double StripHeight = 640, Hint = 58, Size = 72, Apart = 22, Side = 67, BarWidth = 230;
        static readonly Color Rest = Theme.Alpha(Theme.Rgb(0x3A404C), 0.82);
        readonly List<Tool> _tools = new();
        readonly StackPanel _row = Ui.Stack(Orientation.Horizontal);
        readonly PillRow _pills = new();
        readonly Grid _card = new() { Height = 238 }, _strip = new() { Height = Hint, Background = Theme.Solid(0x05070B, 0.94) };
        readonly TextBlock _label = Ui.Text("", 26, null, true), _value = Ui.Text("", 24, Theme.Dim, true);
        readonly Border _track, _fill;
        readonly HintBar _hints;
        readonly StackPanel _line, _status = Ui.Stack(Orientation.Horizontal);
        readonly TranslateTransform _under = new(), _slide = new();
        double _width = 1920;
        int _index, _named = -1;
        bool _onCard;
        AppWindow _target;
        LibraryItem _item;

        public ControlCenter(LoungeApp app) : base(app, true)
        {
            var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            foreach (var (at, strength) in new[] { (0, 0), (0.12, 0.18), (0.26, 0.55), (0.42, 0.84), (0.6, 0.94), (1, 0.97) }) shade.GradientStops.Add(new GradientStop(Theme.Alpha(Theme.InkColor, strength), at));
            shade.Freeze();
            Root.Background = shade;
            Root.RenderTransform = _slide;
            _hints = new HintBar(b => OnPad(b, false));
            _fill = new Border { Background = Theme.Text, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var bar = new Grid { Width = BarWidth, Height = 6 };
            bar.Children.Add(new Border { Background = Theme.Solid(0xFFFFFF, 0.24), CornerRadius = new CornerRadius(3) });
            bar.Children.Add(_fill);
            _track = new Border { Child = bar, Margin = new Thickness(18, 3, 18, 0), VerticalAlignment = VerticalAlignment.Center };
            _line = Ui.Stack(Orientation.Horizontal, _label, _track, _value);
            _line.Height = 40;
            _line.RenderTransform = _under;
            _strip.Children.Add(_hints.At(0, 0, 36, 0, HorizontalAlignment.Right, VerticalAlignment.Center));
            Root.Children.Add(_card.At(Side, 0, Side, Hint + 38 + Size + 72, HorizontalAlignment.Stretch, VerticalAlignment.Bottom));
            Root.Children.Add(_line.At(0, 0, 0, Hint + 38 + Size + 14, HorizontalAlignment.Center, VerticalAlignment.Bottom));
            Root.Children.Add(_row.At(0, 0, 0, Hint + 38, HorizontalAlignment.Center, VerticalAlignment.Bottom));
            Root.Children.Add(_status.At(0, 0, Side, Hint + 38 + Size + 72 + 238 - 36, HorizontalAlignment.Right, VerticalAlignment.Bottom));
            Root.Children.Add(_strip.At(h: HorizontalAlignment.Stretch, v: VerticalAlignment.Bottom));
        }

        public override string Focused => _onCard ? "Card " + _pills.Index : _tools.Count > 0 ? _tools[_index].Label : "";

        void Build()
        {
            _tools.Clear();
            _row.Children.Clear();
            Add(new Tool { Icon = Symbols.Home, Label = "Home", ActionLabel = "Open", Invoke = App.ShowHome });
            Add(new Tool { Icon = Symbols.Windows, Label = "Open windows", ActionLabel = "Open", Invoke = App.ShowSwitcher });
            Add(new Tool { Icon = Symbols.Keyboard, Label = "Keyboard", ActionLabel = "Open", Invoke = () => { Dismiss(true); App.OpenKeyboard(null); } });
            Add(new Tool
            {
                Icon = Symbols.Volume, Label = "Volume", ActionLabel = "Mute", Get = () => Math.Max(0, Audio.Volume), Value = () => Audio.Muted ? "Muted" : Audio.Volume + "%",
                Set = v => { Audio.Volume = v; if (v > 0) Audio.Muted = false; }, Invoke = () => { Audio.Muted = !Audio.Muted; Draw(); },
            });
            if (App.Brightness >= 0)
                Add(new Tool { Icon = Symbols.Brightness, Label = "Brightness", ActionLabel = null, Step = 10, Get = () => App.Brightness, Value = () => App.Brightness + "%", Set = App.SetBrightness });
            Add(new Tool { Icon = Symbols.Play, Label = "Music and video", ActionLabel = "Play or pause", Media = true, Invoke = () => Injector.Tap(Vk.PlayPause) });
            Add(new Tool { Icon = Symbols.Camera, Label = "Take a screenshot", ActionLabel = "Take", Invoke = () => { Dismiss(true); App.TakeScreenshot(); } });
            Add(new Tool { Icon = Symbols.Wifi, Label = "Wi-Fi and network", ActionLabel = "Open", Invoke = () => Launch("ms-settings:network-status") });
            Add(new Tool { Icon = Symbols.Bluetooth, Label = "Bluetooth", ActionLabel = "Open", Invoke = () => Launch("ms-settings:bluetooth") });
            Add(new Tool { Icon = Symbols.Desktop, Label = "Desktop", ActionLabel = "Open", Invoke = App.ShowDesktop });
            Add(new Tool { Icon = Symbols.Power, Label = "Power", ActionLabel = "Open", Invoke = App.ShowPower });

            void Launch(string page) { Dismiss(false); SystemActions.Run(page); }
        }

        void Add(Tool t)
        {
            var i = _tools.Count;
            _tools.Add(t);
            t.Glyph = Ui.Glyph(t.Icon, 29, t.Ink);
            var face = new Border { CornerRadius = new CornerRadius(Size / 2), Child = t.Glyph, Background = t.Face, RenderTransform = t.Scale, RenderTransformOrigin = new Point(0.5, 0.5) };
            t.Element = new Grid { Width = Size, Height = Size, Margin = new Thickness(Apart / 2, 0, Apart / 2, 0), Background = Theme.Clear };
            t.Element.Children.Add(face);
            t.Element.MouseLeftButtonUp += (_, _) => { _index = i; _onCard = false; Draw(); t.Invoke?.Invoke(); };
            t.Element.MouseEnter += (_, _) => { if (_index == i && !_onCard) return; _index = i; _onCard = false; Draw(); };
            _row.Children.Add(t.Element);
        }

        protected override void Opening()
        {
            var front = ReturnTo;
            // Over a game, show that game. From PadLounge's own screen, show whatever was used last.
            var windows = WindowManager.List();
            _target = windows.FirstOrDefault(w => w.Handle == front) ?? (WindowManager.IsOwn(front) ? windows.FirstOrDefault(w => !w.Minimized) : null);
            _item = _target == null ? null : App.Library.Find(_target.ProcessPath, _target.Aumid);
            var m = DisplayOf(front);
            _width = m.Width / Unit(m);
            _index = 0;
            _named = -1;
            _onCard = false;
            Build();
            BuildCard(0);
            // PadLounge's own screen already shows the time and battery at the top.
            _status.Children.Clear();
            if (!WindowManager.IsOwn(front)) _status.Children.Add(new StatusLine(App, 25));
            Draw();
            PlaceOn(m, new Native.RECT(m.Left, m.Bottom - (int)(StripHeight * Unit(m)), m.Right, m.Bottom));
        }

        protected override void Opened()
        {
            Root.Jump(OpacityProperty, 0);
            Root.Fade(1, 220);
            _slide.Jump(TranslateTransform.YProperty, Theme.ReduceMotion ? 0 : 90);
            _slide.Glide(TranslateTransform.YProperty, 0, 520);
            _card.Enter(0, 70, 620, 40);
            _under.Jump(TranslateTransform.YProperty, Theme.ReduceMotion ? 0 : 50);
            _under.Glide(TranslateTransform.YProperty, 0, 560);
            for (int i = 0; i < _tools.Count; i++) _tools[i].Element.Enter(0, 64, 560, 40 + i * 20);
        }

        protected override void Leaving(Action done)
        {
            _slide.To(TranslateTransform.YProperty, Theme.ReduceMotion ? 0 : 70, 170);
            Root.Fade(0, 150, done);
        }

        void BuildCard(int pill)
        {
            _card.Children.Clear();
            if (_target == null) { _pills.Set(0); return; }
            var name = _item?.Name ?? _target.Title;
            var picture = _item ?? new LibraryItem { Id = "window", Name = name, IconSource = _target.ProcessPath };
            var title = Ui.Text(name, 40, null, true, true);
            title.MaxWidth = Math.Max(300, _width - Side * 2 - 424 - 34 - 260);
            var mode = _item != null ? _item.Meta.Mode : App.Settings.ModeFor(_target.ProcessPath);
            var auto = LibraryService.RuleFor(_item) == PadMode.Game ? "Auto (game)" : "Auto";
            _pills.Set(pill,
                new Pill(Symbols.PlaySolid, "Resume", height: 58) { Invoke = () => { WindowManager.Focus(_target.Handle); Dismiss(false); } },
                new Pill(Symbols.Close, "Close", height: 58) { Invoke = CloseTarget },
                new Pill(Symbols.Game, "Controller: " + (mode switch { "Desktop" => "Mouse", "Game" => "Game", _ => auto }), height: 58) { Invoke = NextMode });
            if (_pills.Parent is Panel old) old.Children.Remove(_pills);
            var time = _item == null ? "" : Library.Describe.PlayTime(_item.PlaySeconds);
            var about = Ui.Text(_item?.Kind == ItemKind.Game ? time.Length > 0 ? "Running  ·  " + time + " played" : "Running" : "Open now", 23, Theme.Dim);
            var words = Ui.Stack(Orientation.Vertical, title, about.At(1, 6, 0, 24), _pills).At(424 + 34, 0, 0, 4, v: VerticalAlignment.Bottom);
            _card.Children.Add(Picture(picture).At(v: VerticalAlignment.Center));
            _card.Children.Add(words);
        }

        /// <summary>The game's artwork with its logo, or the icon of an app.</summary>
        FrameworkElement Picture(LibraryItem item)
        {
            var g = new Grid { Width = 424, Height = 238 };
            var face = new Border { CornerRadius = new CornerRadius(14), Background = Theme.Slate };
            g.Children.Add(face);
            if (item.Hero == null) { g.Children.Add(new Tile(item, App.Art, 124, 124, 24)); return g; }
            App.Art.GetFile(item.Hero, 960, a =>
            {
                if (a == null) return;
                var art = new ImageBrush(a.Image) { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
                art.Freeze();
                face.Background = art;
            });
            if (item.Logo == null) return g;
            var shade = new LinearGradientBrush(Theme.Alpha(Theme.InkColor, 0), Theme.Alpha(Theme.InkColor, 0.72), new Point(0.5, 0.35), new Point(0.5, 1));
            shade.Freeze();
            g.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = shade });
            var logo = new Image { MaxWidth = 210, MaxHeight = 86, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            App.Art.GetFile(item.Logo, 640, a => logo.Source = a?.Image);
            g.Children.Add(logo.At(22, 0, 0, 20, v: VerticalAlignment.Bottom));
            return g;
        }

        void CloseTarget()
        {
            var (target, item) = (_target, _item);
            App.ShowHome();
            if (item != null) App.CloseItem(item); else App.CloseWindow(target);
        }

        void NextMode()
        {
            var now = _item != null ? _item.Meta.Mode : App.Settings.ModeFor(_target.ProcessPath);
            var next = now switch { null => "Desktop", "Desktop" => "Game", _ => null };
            if (_item != null) App.Library.Update(_item, m => m.Mode = next);
            else { App.Settings.SetModeFor(_target.ProcessPath, next); App.SettingsChanged(); }
            App.Watcher.Invalidate();
            BuildCard(2);
            Draw();
        }

        void Draw()
        {
            for (int i = 0; i < _tools.Count; i++)
            {
                var on = i == _index && !_onCard;
                _tools[i].Face.Colour(on ? Colors.White : Rest, on ? 110 : 200);
                _tools[i].Ink.Colour(on ? Theme.Rgb(0x0A0C11) : Colors.White, 110);
                _tools[i].Scale.Glide(ScaleTransform.ScaleXProperty, on ? 1.18 : 1, 380);
                _tools[i].Scale.Glide(ScaleTransform.ScaleYProperty, on ? 1.18 : 1, 380);
            }
            _pills.Focus(_onCard);
            var t = _tools[_index];
            if (t.Label == "Volume") t.Glyph.Text = Audio.Muted ? Symbols.Mute : Symbols.Volume;
            _label.Text = _onCard ? "" : t.Label;
            _value.Text = _onCard ? "" : t.Value?.Invoke() ?? "";
            _track.Visibility = !_onCard && t.Get != null ? Visibility.Visible : Visibility.Collapsed;
            if (t.Get != null) _fill.Glide(WidthProperty, BarWidth * t.Get() / 100.0, _named == _index ? 200 : 0);
            PlaceName();

            var hints = new List<(PadButton, string)>();
            if (_onCard) hints.Add((PadButton.A, "Select"));
            else
            {
                if (t.ActionLabel != null) hints.Add((PadButton.A, t.ActionLabel));
                if (t.Get != null) hints.Add((PadButton.DPad, "Adjust"));
                if (t.Media) { hints.Add((PadButton.L1, "Previous")); hints.Add((PadButton.R1, "Next")); }
            }
            hints.Add((PadButton.B, "Close"));
            _hints.Set(hints.ToArray());
        }

        /// <summary>The name of the selected button stands above it and travels along.</summary>
        void PlaceName()
        {
            if (_onCard) { _named = -1; return; }
            _line.InvalidateMeasure();
            _line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var room = Math.Max(0, (_width - Side * 2 - _line.DesiredSize.Width) / 2);
            var x = PadLounge.Core.MathX.Clamp((_index - (_tools.Count - 1) / 2.0) * (Size + Apart), -room, room);
            if (_named < 0) _under.Jump(TranslateTransform.XProperty, x); else _under.Glide(TranslateTransform.XProperty, x, 340);
            if (_named != _index) { _line.Jump(OpacityProperty, _named < 0 ? 0 : 0.35); _line.Fade(1, 200); }
            _named = _index;
        }

        public override void OnPad(PadButton b, bool repeat)
        {
            var t = _tools[_index];
            switch (b)
            {
                case PadButton.Left or PadButton.Right:
                    var step = b == PadButton.Left ? -1 : 1;
                    if (_onCard) { if (_pills.Move(step)) Sfx.Move(); else if (!repeat) Sfx.Edge(); break; }
                    var next = _index + step;
                    if (next < 0 || next >= _tools.Count) { if (!repeat) Sfx.Edge(); break; }
                    _index = next;
                    Sfx.Move();
                    break;
                case PadButton.Up or PadButton.Down when !_onCard && t.Get != null:
                    t.Set(PadLounge.Core.MathX.Clamp(t.Get() + (b == PadButton.Up ? t.Step : -t.Step), 0, 100));
                    Sfx.Move();
                    break;
                case PadButton.Up when !_onCard && !repeat && _pills.Count > 0: _onCard = true; Sfx.Move(); break;
                case PadButton.Down when _onCard && !repeat: _onCard = false; Sfx.Move(); break;
                case PadButton.L1 when t.Media && !_onCard && !repeat: Injector.Tap(Vk.PreviousTrack); Sfx.Select(); break;
                case PadButton.R1 when t.Media && !_onCard && !repeat: Injector.Tap(Vk.NextTrack); Sfx.Select(); break;
                case PadButton.A when !repeat:
                    Sfx.Select();
                    if (_onCard) _pills.Press(); else t.Invoke?.Invoke();
                    return;
                case PadButton.View when !repeat: App.ShowSwitcher(); return;
                case PadButton.B when !repeat: Sfx.Back(); Dismiss(true); return;
                default: return;
            }
            Draw();
        }
    }
}
