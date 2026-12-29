using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PadLounge.Control;
using PadLounge.Input;
using PadLounge.Library;

namespace PadLounge.UI
{
    /// <summary>A panel that slides in from the right with a title and a list.</summary>
    internal sealed class SideMenu : Screen
    {
        readonly Func<SideMenu, IEnumerable<Row>> _rows;
        readonly TextBlock _title, _subtitle;
        readonly Border _panel;
        public readonly ListMenu List = new();
        public PadButton CloseButton = PadButton.Menu;
        public int StartIndex = -1;
        public string Subtitle { set => _subtitle.Text = value; }
        public override string Focused => _title.Text + " > " + List.Selected?.Title;

        public SideMenu(LoungeApp app, string title, string subtitle, Func<SideMenu, IEnumerable<Row>> rows) : base(app)
        {
            _rows = rows;
            var column = new DockPanel();
            _title = Ui.Text(title, 34, null, true, true).At(34, 34, 34);
            _subtitle = Ui.Text(subtitle ?? "", 20, Theme.Dim).At(34, 4, 34, string.IsNullOrEmpty(subtitle) ? 0 : 18);
            DockPanel.SetDock(_title, Dock.Top);
            DockPanel.SetDock(_subtitle, Dock.Top);
            column.Children.Add(_title);
            column.Children.Add(_subtitle);
            column.Children.Add(List.At(12, 0, 12, 14, HorizontalAlignment.Stretch, VerticalAlignment.Stretch));
            _panel = new Border { Width = 600, Background = Theme.Sheet, CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 32, 32, 90), HorizontalAlignment = HorizontalAlignment.Right, Child = column };
            Children.Add(_panel);
            // Clicking outside the panel closes it.
            MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == this) Shell.CloseModal(this); };
        }

        public override void Shown() { List.SetRows(_rows(this), StartIndex); _panel.Enter(120, 0, 460); }
        public override void Leave(Action done) { if (_panel.RenderTransform is TranslateTransform { IsFrozen: false } t) t.Glide(TranslateTransform.XProperty, 90, 320); _panel.Fade(0, 150, done); }
        public override void Refresh() => Rebuild();
        public void Rebuild(int index = -1) => List.SetRows(_rows(this), index >= 0 ? index : List.Index);
        public void Close() => Shell.CloseModal(this);

        public override bool OnPad(PadButton b, bool repeat)
        {
            if (List.OnPad(b, repeat)) return true;
            if (b == CloseButton && !repeat) { Close(); return true; }
            return b != PadButton.B;
        }
    }

    /// <summary>Asks one question. The safe answer is selected first.</summary>
    internal sealed class ConfirmDialog : Screen
    {
        readonly PillRow _buttons = new();
        readonly Border _card;

        public ConfirmDialog(LoungeApp app, string title, string message, string yes, Action confirmed, string no = "Cancel", Action declined = null) : base(app)
        {
            var text = Ui.Text(message, 25, Theme.Dim);
            text.TextWrapping = TextWrapping.Wrap;
            text.LineHeight = 36;
            var heading = Ui.Text(title, 40, null, true, true).At(0, 0, 0, 16);
            heading.TextWrapping = TextWrapping.Wrap;
            _buttons.Set(0,
                no == null ? null : new Pill(null, no) { Invoke = () => { Shell.CloseModal(this); declined?.Invoke(); } },
                new Pill(null, yes, no == null) { Invoke = () => { Shell.CloseModal(this); confirmed?.Invoke(); } });
            _buttons.Focus(true);
            _card = new Border
            {
                Width = 820, Background = Theme.Sheet, CornerRadius = new CornerRadius(22), Padding = new Thickness(52, 44, 52, 48),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Stack(Orientation.Vertical, heading, text, _buttons.At(0, 38)),
            };
            Children.Add(_card);
        }

        public override void Shown() { _card.Jump(OpacityProperty, 0); _card.Zoom(0.92, 1, 1, 420); }

        public override bool OnPad(PadButton b, bool repeat)
        {
            if (b is PadButton.Left or PadButton.Right) { if (_buttons.Move(b == PadButton.Left ? -1 : 1)) Sfx.Move(); return true; }
            if (b == PadButton.A && !repeat) { Sfx.Select(); _buttons.Press(); return true; }
            return b != PadButton.B;
        }
    }

    /// <summary>Shown while a game or app starts: the page melts away, its artwork fills the screen and its logo comes forward.</summary>
    internal sealed class LaunchOverlay : Screen
    {
        readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        readonly TextBlock _status = Ui.Text("Starting", 26);
        readonly RotateTransform _turn = new();
        readonly LibraryItem _item;
        readonly FrameworkElement _face, _line;
        int _seconds;

        public override bool Dims => false;
        public override bool Immersive => true;

        public LaunchOverlay(LoungeApp app, LibraryItem item) : base(app)
        {
            _item = item;
            var shade = new RadialGradientBrush(Theme.Alpha(Theme.InkColor, 0.66), Theme.Alpha(Theme.InkColor, 0.28)) { RadiusX = 0.6, RadiusY = 0.6 };
            shade.Freeze();
            Background = shade;
            _face = Face(app, item).At(0, 0, 0, 40, HorizontalAlignment.Center, VerticalAlignment.Center);
            Children.Add(_face);
            var arc = new Path
            {
                Data = Geometry.Parse("M 15,2 A 13,13 0 0 1 28,15"), Stroke = Theme.Text, StrokeThickness = 3.5, Width = 30, Height = 30,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransform = _turn, RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var circle = new Grid { Width = 30, Height = 30, Margin = new Thickness(0, 0, 16, 0) };
            circle.Children.Add(new Ellipse { Stroke = Theme.Solid(0xFFFFFF, 0.25), StrokeThickness = 3.5, Margin = new Thickness(0.25) });
            circle.Children.Add(arc);
            _line = Ui.Stack(Orientation.Horizontal, circle, _status).At(0, 0, 0, 112, HorizontalAlignment.Center, VerticalAlignment.Bottom);
            Children.Add(_line);
            _timer.Tick += (_, _) => Tick();
        }

        static FrameworkElement Face(LoungeApp app, LibraryItem item)
        {
            var name = Ui.Text(item.Name, 76, null, true, true).At(h: HorizontalAlignment.Center, v: VerticalAlignment.Center);
            if (item.Logo != null)
            {
                var g = new Grid();
                var logo = new Image { MaxWidth = 720, MaxHeight = 400, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
                name.Visibility = Visibility.Collapsed;
                g.Children.Add(logo);
                g.Children.Add(name);
                app.Art.GetFile(item.Logo, 0, a => { if (a != null) logo.Source = a.Image; else name.Visibility = Visibility.Visible; });
                return g;
            }
            return item.Hero != null ? name : Ui.Stack(Orientation.Vertical, new Tile(item, app.Art, 220, 220, 24).At(0, 0, 0, 40, HorizontalAlignment.Center), Named(name));
        }

        static TextBlock Named(TextBlock name) { name.FontSize = 48; return name; }

        public override (PadButton, string)[] Hints => new[] { (PadButton.A, "See open windows"), (PadButton.B, "Hide this") };

        public override void Shown()
        {
            Shell.Backdrop.Set(_item);
            this.Jump(OpacityProperty, 0);
            this.Fade(1, 420);
            _face.Jump(OpacityProperty, 0);
            _face.Zoom(0.8, 1, 1, 1100);
            _line.Enter(0, 24, 700, 420);
            _timer.Start();
            if (Theme.ReduceMotion) return;
            _turn.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.95)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        }

        public override void Hidden() { _timer.Stop(); _turn.BeginAnimation(RotateTransform.AngleProperty, null); }

        void Tick()
        {
            _seconds++;
            if (_seconds == 3) Shell.ShowStrip();
            if (_seconds == 12) _status.Text = _item.Source is "Steam" or "Epic Games" or "GOG" or "Ubisoft" ? $"Waiting for {_item.Source}. It may be updating or asking a question." : "Still starting";
            if (_seconds >= 45) Shell.CloseModal(this);
        }

        public override bool OnPad(PadButton b, bool repeat)
        {
            // Store launchers sometimes ask a question in a window of their own.
            if (b == PadButton.A && !repeat && _seconds > 0) App.ShowSwitcher();
            return b != PadButton.B;
        }
    }

    /// <summary>Everything you can do with one game or app.</summary>
    internal static class ItemMenu
    {
        public static SideMenu Create(LoungeApp app, LibraryItem item) => new(app, item.Name, item.Source == "Windows" ? "App" : item.Source, menu => Rows(app, item, menu));

        static IEnumerable<Row> Rows(LoungeApp app, LibraryItem item, SideMenu menu)
        {
            var library = app.Library;
            var game = item.Kind == ItemKind.Game;
            yield return new Row { Icon = Icon.Play, Title = item.Running ? "Resume" : game ? "Play" : "Open", Invoke = () => { menu.Close(); app.Open(item); } };
            if (item.Running) yield return new Row { Icon = Icon.Close, Title = "Close", Invoke = () => { menu.Close(); app.CloseItem(item); } };
            yield return new Row { Icon = item.Meta.Pinned ? Icon.Unpin : Icon.Pin, Title = item.Meta.Pinned ? "Unpin from the front" : "Pin to the front", Invoke = () => { menu.Close(); library.Update(item, m => m.Pinned = !m.Pinned); } };
            yield return new Row { Icon = item.Meta.Hidden ? Icon.Show : Icon.Hide, Title = item.Meta.Hidden ? "Show in library" : "Hide from library", Invoke = () => { menu.Close(); library.Update(item, m => m.Hidden = !m.Hidden); } };
            yield return new Row { Icon = game ? Icon.Apps : Icon.Game, Title = game ? "Move to Apps" : "Move to Games", Invoke = () => { menu.Close(); library.Update(item, m => m.Kind = game ? "App" : "Game"); } };

            yield return Row.Section("Controller");
            yield return Row.Choice(Icon.Mouse, "In this app", null, new[] { "", "Desktop", "Game" }, () => item.Meta.Mode ?? "",
                v => { library.Update(item, m => m.Mode = v == "" ? null : v); app.Watcher.Invalidate(); },
                v => v switch { "Desktop" => "Mouse", "Game" => "Game", _ => game ? "Auto (game)" : "Auto (mouse)" });

            yield return Row.Section("Files");
            var folder = item.InstallDir ?? (string.IsNullOrEmpty(item.ExePath) ? null : System.IO.Path.GetDirectoryName(item.ExePath));
            if (!string.IsNullOrEmpty(folder) && System.IO.Directory.Exists(folder))
                yield return new Row { Icon = Icon.Folder, Title = "Open folder", Invoke = () => { menu.Close(); SystemActions.Run("explorer.exe", "\"" + folder + "\""); } };
            if (library.IsCustom(item))
                yield return new Row { Icon = Icon.Delete, Title = "Remove from PadLounge", Detail = "The program itself stays on your PC", Danger = true, Invoke = () => { menu.Close(); library.RemoveCustom(item); } };
        }
    }

    internal static class PowerMenu
    {
        public static SideMenu Create(LoungeApp app) => new(app, "Power", null, menu => Rows(app, act => { menu.Close(); act(); }));

        static IEnumerable<Row> Rows(LoungeApp app, Action<Action> run)
        {
            void ask(string title, string message, string yes, Action act) => app.Home.OpenModal(new ConfirmDialog(app, title, message, yes, act));
            yield return new Row { Icon = Icon.Moon, Title = "Sleep", Invoke = () => run(SystemActions.Sleep) };
            yield return new Row { Icon = Icon.Restart, Title = "Restart", Invoke = () => run(() => ask("Restart this PC?", "Open games and apps will close. Save your progress first.", "Restart", SystemActions.Restart)) };
            yield return new Row { Icon = Icon.Power, Title = "Shut down", Invoke = () => run(() => ask("Shut down this PC?", "Open games and apps will close. Save your progress first.", "Shut down", SystemActions.ShutDown)) };
            yield return new Row { Icon = Icon.Lock, Title = "Lock", Detail = "You need a keyboard or Windows Hello to unlock", Invoke = () => run(SystemActions.Lock) };
            yield return new Row { Icon = Icon.SignOut, Title = "Sign out", Detail = "You need a keyboard or Windows Hello to sign in", Invoke = () => run(() => ask("Sign out?", "Open games and apps will close. You need a keyboard or Windows Hello to sign in again.", "Sign out", SystemActions.SignOut)) };
            yield return Row.Section("PadLounge");
            yield return new Row { Icon = Icon.Desktop, Title = "Go to the desktop", Detail = "The controller becomes a mouse", Invoke = () => run(app.ShowDesktop) };
            yield return new Row { Icon = Icon.Close, Title = "Exit PadLounge", Detail = "The controller stops working as a mouse", Invoke = () => run(() => ask("Exit PadLounge?", "The controller will stop controlling Windows until you open PadLounge again.", "Exit", app.Exit)) };
        }
    }

    /// <summary>What the controls do. Shown on first run and from Settings.</summary>
    internal sealed class ControlsGuide : Screen
    {
        readonly StackPanel _body = new();
        readonly TextBlock _heading = Ui.Text("", 46, null, true, true);
        readonly StackPanel _dots = Ui.Stack(Orientation.Horizontal);
        readonly Border _card;
        readonly bool _welcome;
        int _page;

        static readonly string[] Titles = { "Welcome to PadLounge", "On the desktop", "Moving windows", "Typing" };

        public ControlsGuide(LoungeApp app, bool welcome) : base(app)
        {
            _welcome = welcome;
            _page = welcome ? 0 : 1;
            _body.MinHeight = 500;
            _card = new Border
            {
                Width = 1180, Background = Theme.Sheet, CornerRadius = new CornerRadius(22), Padding = new Thickness(60, 50, 60, 40),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Stack(Orientation.Vertical, _heading.At(0, 0, 0, 28), _body, _dots.At(0, 20, h: HorizontalAlignment.Center)),
            };
            Children.Add(_card);
            Draw(0);
        }

        public override (PadButton, string)[] Hints => new[] { (PadButton.A, _page == Titles.Length - 1 ? "Done" : "Next"), (PadButton.B, "Close") };
        public override void Shown() { _card.Jump(OpacityProperty, 0); _card.Zoom(0.92, 1, 1, 420); }
        public override void Hidden() { if (_welcome) { App.Settings.SeenWelcome = true; App.Settings.Save(); } }

        void Draw(int direction)
        {
            _heading.Text = Titles[_page];
            _body.Children.Clear();
            string Action(PadButton b) => ButtonMap.Label(App.Settings.ActionFor(b));
            switch (_page)
            {
                case 0:
                    Say("PadLounge runs your PC from a controller: start games, move windows, use the mouse, type and change settings.");
                    Line("Open the Control Center, from any game or app", PadButton.Guide);
                    Line("Hold it to come back to this screen", PadButton.Guide);
                    Line("Press both together if your controller has no such button", PadButton.View, PadButton.Menu);
                    Line("See every open window and switch between them", PadButton.View);
                    Say("In a game the controller belongs to the game. Everywhere else it moves the mouse.");
                    break;
                case 1:
                    Line("Move the mouse", PadButton.LeftStick);
                    Line("Scroll", PadButton.RightStick);
                    Line("Arrow keys", PadButton.DPad);
                    foreach (var b in new[] { PadButton.A, PadButton.X, PadButton.B, PadButton.Y, PadButton.L2, PadButton.View, PadButton.Menu }) Line(Action(b), b);
                    Say("Change any button in Settings, under Buttons.");
                    break;
                case 2:
                    var hold = Array.Find(ButtonMap.Mappable, b => App.Settings.ActionFor(b) == PadAction.WindowControl);
                    if (hold == PadButton.None) { Say("No button is set to Move windows. Choose one in Settings, under Buttons."); break; }
                    Line("Hold this, then:", hold);
                    Line("Move the window", PadButton.LeftStick);
                    Line("Resize it", PadButton.RightStick);
                    Line("Snap it to a side or corner, maximize or minimize", PadButton.DPad);
                    Line("Maximize or restore", PadButton.A);
                    Line("Close it", PadButton.B);
                    Line("Center it", PadButton.X);
                    Line("Minimize it", PadButton.Y);
                    Line("Send it to the other display", PadButton.L1, PadButton.R1);
                    break;
                case 3:
                    Say("The keyboard opens when you click a text box, or when you press the keyboard button.");
                    Line("Choose a key and press it", PadButton.LeftStick, PadButton.A);
                    Line("Delete", PadButton.X);
                    Line("Space", PadButton.Y);
                    Line("Capital letters. Press the left stick for caps lock", PadButton.L2);
                    Line("Enter, and close the keyboard", PadButton.R2);
                    Line("Move the text cursor", PadButton.L1, PadButton.R1);
                    Line("Symbols, accents, and keys like copy, paste and F1 to F12", PadButton.View);
                    Line("Move the mouse. Press it to click", PadButton.RightStick);
                    break;
            }
            _dots.Children.Clear();
            for (int i = 0; i < Titles.Length; i++) _dots.Children.Add(new Ellipse { Width = 11, Height = 11, Margin = new Thickness(6), Fill = i == _page ? Theme.Text : Theme.Line });
            if (direction != 0) { _body.Enter(direction * 50, 0); Shell.UpdateHints(); }
        }

        void Say(string text)
        {
            var t = Ui.Text(text, 25, Theme.Dim).At(0, 6, 0, 18);
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = 36;
            _body.Children.Add(t);
        }

        void Line(string text, params PadButton[] buttons)
        {
            var glyphs = Ui.Stack(Orientation.Horizontal);
            glyphs.Width = 156;
            foreach (var b in buttons) glyphs.Children.Add(new PadGlyph(b, 40).At(0, 0, 12));
            var line = Ui.Stack(Orientation.Horizontal, glyphs, Ui.Text(text, 25));
            line.Margin = new Thickness(0, 5, 0, 5);
            _body.Children.Add(line);
        }

        void Go(int step)
        {
            var next = _page + step;
            if (next >= Titles.Length) { Shell.CloseModal(this); return; }
            if (next < 0) { Sfx.Edge(); return; }
            _page = next;
            Sfx.Move();
            Draw(step);
        }

        public override bool OnPad(PadButton b, bool repeat)
        {
            if (repeat) return true;
            if (b is PadButton.A or PadButton.Right or PadButton.R1) Go(1);
            else if (b is PadButton.Left or PadButton.L1) Go(-1);
            return b != PadButton.B;
        }
    }
}
