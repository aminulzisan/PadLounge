using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PadLounge.Control;
using PadLounge.Input;
using PadLounge.Library;
using Path = System.IO.Path;

namespace PadLounge.UI
{
    /// <summary>Groups on the left, the chosen group's settings on the right. Changes apply at once.</summary>
    internal sealed class SettingsScreen : Screen
    {
        readonly ListMenu _groups = new(), _list = new();
        readonly (string Icon, string Name, Func<IEnumerable<Row>> Rows)[] _all;
        bool _inList, _seen;
        int _group;

        public SettingsScreen(LoungeApp app) : base(app)
        {
            _all = new (string, string, Func<IEnumerable<Row>>)[]
            {
                (Icon.Settings, "General", General), (Icon.Game, "Controller", Controller), (Icon.Mouse, "Buttons", Buttons),
                (Icon.Keyboard, "Typing", Typing), (Icon.Library, "Library", LibraryRows), (Icon.Windows, "This PC", System), (Icon.Help, "Help", Help),
            };
            Children.Add(Ui.Text("Settings", 33, null, true, true).At(69, 68));
            _groups.KeepMark = true;
            _groups.Width = 400;
            Children.Add(_groups.At(47, 150, 0, 58, v: VerticalAlignment.Stretch));
            _list.MaxWidth = 1180;
            var area = new Grid();
            area.Children.Add(_list.At(0, 0, 0, 0, HorizontalAlignment.Stretch, VerticalAlignment.Stretch));
            Children.Add(area.At(520, 150, 67, 58, HorizontalAlignment.Stretch, VerticalAlignment.Stretch));

            _groups.SetRows(_all.Select((g, i) => new Row { Icon = g.Icon, Title = g.Name, Invoke = () => { Fill(-1); Enter(true); } }));
            _groups.SelectionChanged += () =>
            {
                Fill(-1);
                _list.Enter(0, _groups.Index >= _group ? 44 : -44, 420);
                _group = _groups.Index;
                if (_inList) Enter(false);
            };
            _list.SelectionChanged += () => { if (!_inList) Enter(true); };
            _list.Focus(false);
            Fill(-1);
        }

        public override string Focused => _all[_groups.Index].Name + (_inList ? " > " + _list.Selected?.Title : "");

        public override (PadButton, string)[] Hints => !_inList
            ? new[] { (PadButton.A, "Open"), (PadButton.B, "Back") }
            : _list.Selected?.Adjust != null ? new[] { (PadButton.DPad, "Change"), (PadButton.B, "Back") } : new[] { (PadButton.A, "Select"), (PadButton.B, "Back") };

        void Fill(int keep) => _list.SetRows(_all[_groups.Index].Rows(), keep);
        public override void Refresh() => Fill(_list.Index);

        public override void Shown()
        {
            App.ReadBrightness(() => _list.Refresh());
            if (_seen) return;
            _seen = true;
            _groups.Enter(-50, 0, 520);
            _list.Enter(70, 0, 560, 50);
        }

        void Enter(bool inList)
        {
            _inList = inList;
            _groups.Focus(!inList);
            _list.Focus(inList);
            Shell.UpdateHints();
        }

        public override bool OnPad(PadButton b, bool repeat)
        {
            if (!_inList)
            {
                if (b == PadButton.Right && !repeat) { Sfx.Move(); Enter(true); return true; }
                if (_groups.OnPad(b, repeat)) return true;
                return b != PadButton.B;
            }
            if (_list.OnPad(b, repeat)) { Shell.UpdateHints(); return true; }
            if (repeat) return true;
            if (b is PadButton.B or PadButton.Left) { Sfx.Back(); Enter(false); }
            return true;
        }

        // ---- Groups ----------------------------------------------------------------------------------------------

        PadLounge.Core.Settings S => App.Settings;

        Action<T> Set<T>(Action<T> change) => v => { change(v); App.SettingsChanged(); };

        IEnumerable<Row> General()
        {
            yield return Row.Section("Look and sound");
            var accent = Row.Choice(Icon.Colour, "Accent color", null, Theme.Accents.Keys.ToList(), () => S.Highlight, Set<string>(v => S.Highlight = v));
            accent.Swatch = () => Theme.Rgb(Theme.Accents.TryGetValue(S.Highlight ?? "", out var rgb) ? rgb : Theme.Accents[Theme.DefaultAccent]);
            yield return accent;
            yield return Row.Switch(Icon.Sound, "Menu sounds", null, () => S.Sounds, Set<bool>(v => S.Sounds = v));
            yield return Row.Switch(Icon.Motion, "Reduce motion", "Pages appear without sliding or zooming", () => S.ReduceMotion, Set<bool>(v => S.ReduceMotion = v));
            var displays = WindowManager.Displays();
            if (displays.Count > 1)
                yield return Row.Choice(Icon.Desktop, "Show PadLounge on", null, Enumerable.Range(0, displays.Count).Select(i => i.ToString()).ToList(), () => Math.Min(S.Display, displays.Count - 1).ToString(),
                    Set<string>(v => { S.Display = int.Parse(v); App.Home.Place(); }), v => { var i = int.Parse(v); return (i == 0 ? "Main display" : "Display " + (i + 1)) + $"  {displays[i].Monitor.Width} × {displays[i].Monitor.Height}"; });

            yield return Row.Section("When PadLounge opens");
            yield return Row.Switch(Icon.Power, "Start with Windows", "Go straight from sign-in to your games", () => SystemActions.StartsWithWindows, v => SystemActions.StartsWithWindows = v);
            yield return Row.Switch(Icon.Game, "Open when a controller connects", null, () => S.OpenOnConnect, Set<bool>(v => S.OpenOnConnect = v));
            yield return Row.Switch(Icon.Home, "Come back after a game closes", null, () => S.ReturnAfterGame, Set<bool>(v => S.ReturnAfterGame = v));
        }

        IEnumerable<Row> Controller()
        {
            yield return new Row { Icon = Icon.Game, Title = "Test the controller", Detail = "See sticks, triggers and buttons live", Value = () => App.Input.Active?.Name ?? "Not connected", Invoke = () => Shell.OpenModal(new PadTester(App)) };
            if (App.Input.Adjustable is { } pad)
            {
                var own = S.PadMapFor(pad.Key) != null;
                yield return new Row { Icon = Icon.Tag, Title = "Set up the buttons", Detail = pad.Name + ", if its buttons do the wrong thing", Value = () => own ? "Your own" : "Automatic", Invoke = () => Shell.OpenModal(new PadSetupScreen(App, pad)) };
                if (own) yield return new Row { Icon = Icon.Refresh, Title = "Go back to automatic buttons", Invoke = () => { S.SetPadMap(pad.Key, null); pad.UseMap(null); App.SettingsChanged(); Refresh(); } };
            }

            yield return Row.Section("Mouse");
            yield return Row.Slider(Icon.Mouse, "Pointer speed", null, 1, 10, 1, () => S.CursorSpeed, Set<int>(v => S.CursorSpeed = v));
            yield return Row.Slider(Icon.Mouse, "Scroll speed", null, 1, 10, 1, () => S.ScrollSpeed, Set<int>(v => S.ScrollSpeed = v));
            yield return Row.Slider(Icon.Game, "Stick dead zone", "Raise this if the pointer drifts by itself", 4, 40, 2, () => S.DeadZone, Set<int>(v => S.DeadZone = v), v => v + "%");

            yield return Row.Section("Buttons");
            yield return Row.Choice(Icon.Text, "Button pictures", null, new[] { "Auto", "Xbox", "PlayStation" }, () => S.Glyphs, Set<string>(v => S.Glyphs = v), v => v == "Auto" ? "Match the controller" : v);
            yield return Row.Switch(Icon.Refresh, "Swap confirm and back", "Outside games, the right-hand button confirms and the bottom one goes back", () => S.SwapConfirm, Set<bool>(v => S.SwapConfirm = v));
            yield return Row.Switch(Icon.Home, "Two buttons for the Control Center", "Press View and Menu (Create and Options) together instead of the logo button", () => S.GuideChord, Set<bool>(v => S.GuideChord = v));
            yield return Row.Switch(Icon.Motion, "Vibration", null, () => S.Vibration, Set<bool>(v => S.Vibration = v));

            yield return Row.Section("PlayStation and other controllers");
            yield return Row.Switch(Icon.Game, "Read them directly", "Turn off if another program, such as DS4Windows, already converts yours", () => S.ReadDirectly, Set<bool>(v => S.ReadDirectly = v));
            yield return Row.Switch(Icon.Mouse, "Touchpad moves the mouse", null, () => S.TouchpadCursor, Set<bool>(v => S.TouchpadCursor = v));
        }

        IEnumerable<Row> Buttons()
        {
            yield return Row.Section("What each button does outside games");
            foreach (var button in ButtonMap.Mappable)
            {
                var b = button;
                yield return new Row { Button = b, Title = Glyphs.Name(b), Value = () => ButtonMap.Label(S.ActionFor(b)), Invoke = () => Shell.OpenModal(Choose(b)) };
            }
            yield return Row.Section("Start again");
            yield return new Row { Icon = Icon.Refresh, Title = "Use the original buttons", Invoke = () => { S.Buttons = new Dictionary<string, string>(); App.SettingsChanged(); _list.Refresh(); App.Notify(Icon.Refresh, "Buttons are back to the original layout"); } };
        }

        SideMenu Choose(PadButton button)
        {
            var actions = (PadAction[])Enum.GetValues(typeof(PadAction));
            return new SideMenu(App, Glyphs.Name(button), "Choose what this button does", menu => actions.Select(a => new Row
            {
                Icon = S.ActionFor(button) == a ? Icon.Check : null, Title = ButtonMap.Label(a),
                Invoke = () => { S.SetAction(button, a); App.SettingsChanged(); menu.Close(); _list.Refresh(); },
            })) { StartIndex = Array.IndexOf(actions, S.ActionFor(button)) };
        }

        IEnumerable<Row> Typing()
        {
            yield return Row.Switch(Icon.Keyboard, "Open the keyboard for me", "When you click a text box with the controller", () => S.AutoKeyboard, Set<bool>(v => S.AutoKeyboard = v));
            yield return Row.Choice(Icon.Text, "Letter layout", null, KeyboardLayout.Names, () => S.KeyboardLayout, Set<string>(v => S.KeyboardLayout = v));
        }

        IEnumerable<Row> LibraryRows()
        {
            yield return new Row { Icon = Icon.Refresh, Title = "Look for games and apps again", Value = () => App.Library.Scanning ? "Looking…" : "", Invoke = App.Library.Rescan };
            yield return new Row { Icon = Icon.Add, Title = "Add a game", Detail = "Choose a program file that PadLounge did not find", Invoke = () => Shell.OpenModal(ProgramPicker.Create(App, ItemKind.Game)) };
            yield return new Row { Icon = Icon.Add, Title = "Add an app", Invoke = () => Shell.OpenModal(ProgramPicker.Create(App, ItemKind.App)) };
            yield return new Row { Icon = Icon.Hide, Title = "Hidden games and apps", Value = () => App.Library.Hidden().Count.ToString(), Invoke = () => Shell.Open(new LibraryScreen(App, ItemKind.Game, true)) };
        }

        IEnumerable<Row> System()
        {
            yield return Row.Slider(Icon.Volume, "Volume", null, 0, 100, 5, () => Math.Max(0, Audio.Volume), v => { Audio.Volume = v; if (v > 0) Audio.Muted = false; }, v => Audio.Muted ? "Muted" : v + "%");
            if (App.Brightness >= 0)
                yield return Row.Slider(Icon.Brightness, "Brightness", null, 0, 100, 10, () => App.Brightness, App.SetBrightness, v => v + "%");

            yield return Row.Section("Windows settings");
            foreach (var (icon, title, page) in new[]
            {
                (Icon.Wifi, "Wi-Fi and network", "network-status"), (Icon.Bluetooth, "Bluetooth and devices", "bluetooth"), (Icon.Desktop, "Display", "display"),
                (Icon.Volume, "Sound", "sound"), (Icon.Restart, "Windows Update", "windowsupdate"), (Icon.Apps, "Installed apps", "appsfeatures"),
            })
                yield return new Row { Icon = icon, Title = title, Invoke = () => SystemActions.Run("ms-settings:" + page) };

            yield return Row.Section("Permissions");
            yield return Row.Switch(Icon.Game, "Xbox button also opens Game Bar", "Turn off so the button only opens the Control Center", () => SystemActions.GameBarUsesGuide, v => SystemActions.GameBarUsesGuide = v);
            if (SystemActions.IsAdministrator) yield return new Row { Icon = Icon.Shield, Title = "Running as administrator", Detail = "The controller works in every window" };
            else yield return new Row { Icon = Icon.Shield, Title = "Restart as administrator", Detail = "Needed to control installers and other administrator windows. Windows asks you to approve with a mouse or keyboard.", Invoke = App.RestartAsAdministrator };
        }

        IEnumerable<Row> Help()
        {
            yield return new Row { Icon = Icon.Help, Title = "Controls", Detail = "Mouse, windows and typing", Invoke = () => Shell.OpenModal(new ControlsGuide(App, false)) };
            yield return new Row { Icon = Icon.Folder, Title = "Open PadLounge's data folder", Detail = App.Options.DataDir, Invoke = () => SystemActions.Run("explorer.exe", "\"" + App.Options.DataDir + "\"") };
            yield return new Row { Icon = Icon.Info, Title = "Version", Detail = "Free and open source under the GNU GPL 3.0. github.com/aminulzisan/PadLounge", Value = () => typeof(LoungeApp).Assembly.GetName().Version.ToString(2) };
        }
    }

    /// <summary>Finds a program file with the controller alone.</summary>
    internal static class ProgramPicker
    {
        public static SideMenu Create(LoungeApp app, ItemKind kind)
        {
            string folder = null;
            return new SideMenu(app, kind == ItemKind.Game ? "Add a game" : "Add an app", "Choose a drive", menu => Rows());

            IEnumerable<Row> Rows()
            {
                var menu = (SideMenu)app.Home.Modal;
                void Go(string to) { folder = to; menu.Subtitle = to ?? "Choose a drive"; menu.Rebuild(0); }
                if (folder == null)
                {
                    foreach (var place in new[] { Environment.SpecialFolder.Desktop, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
                    {
                        var path = Environment.GetFolderPath(place);
                        if (Directory.Exists(path)) yield return new Row { Icon = Icon.Folder, Title = Path.GetFileName(path), Detail = path, Invoke = () => Go(path) };
                    }
                    foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
                    {
                        var root = drive.RootDirectory.FullName;
                        yield return new Row { Icon = Icon.Folder, Title = root, Detail = drive.VolumeLabel is { Length: > 0 } label ? label : null, Invoke = () => Go(root) };
                    }
                    yield break;
                }
                yield return new Row { Icon = Icon.Left, Title = "Up one folder", Invoke = () => Go(Directory.GetParent(folder)?.FullName) };
                foreach (var file in List(d => d.GetFiles("*.exe")))
                    yield return new Row { Icon = Icon.Play, Title = file.Name, Detail = Description(file.FullName), Invoke = () => { menu.Close(); var item = app.Library.AddCustom(file.FullName, kind); app.Notify(Icon.Check, item.Name + " added"); } };
                foreach (var d in List(d => d.GetDirectories()))
                    yield return new Row { Icon = Icon.Folder, Title = d.Name, Invoke = () => Go(d.FullName) };
            }

            IEnumerable<T> List<T>(Func<DirectoryInfo, T[]> read) where T : FileSystemInfo
            {
                try { return read(new DirectoryInfo(folder)).Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).OrderBy(f => f.Name).Take(400).ToList(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new T[0]; }
            }

            static string Description(string exe)
            {
                try { return global::System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription is { Length: > 0 } d ? d : null; }
                catch (IOException) { return null; }
            }
        }
    }

    /// <summary>Shows exactly what PadLounge reads from the controller.</summary>
    internal sealed class PadTester : Screen
    {
        static readonly PadButton[] Shown_ =
        {
            PadButton.A, PadButton.B, PadButton.X, PadButton.Y, PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right,
            PadButton.L1, PadButton.R1, PadButton.L3, PadButton.R3, PadButton.View, PadButton.Menu, PadButton.Guide, PadButton.Touch,
        };
        const double Dial = 220;
        readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        readonly PadGlyph[] _buttons;
        readonly Ellipse[] _dots = new Ellipse[2], _zones = new Ellipse[2];
        readonly Border[] _fills = new Border[2];
        readonly TextBlock _name = Ui.Text("", 24, Theme.Dim);
        readonly Border _card;
        long _backSince;

        public PadTester(LoungeApp app) : base(app)
        {
            // Pictures follow the swap setting, so ask for the opposite one to show the real button.
            static PadButton Real(PadButton b) => !Glyphs.Swapped ? b : b == PadButton.A ? PadButton.B : b == PadButton.B ? PadButton.A : b;
            _buttons = Shown_.Select(b => new PadGlyph(Real(b), 52)).ToArray();
            var live = Ui.Stack(Orientation.Horizontal, Trigger(0, PadButton.L2), Stick(0), Stick(1), Trigger(1, PadButton.R2)).At(0, 34, h: HorizontalAlignment.Center);
            var grid = new UniformGrid { Columns = 8, Width = 8 * 96, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 34, 0, 0) };
            foreach (var g in _buttons) { g.Margin = new Thickness(0, 10, 0, 10); g.HorizontalAlignment = HorizontalAlignment.Center; grid.Children.Add(g); }
            _card = new Border
            {
                Background = Theme.Sheet, CornerRadius = new CornerRadius(22), Padding = new Thickness(60, 46, 60, 40), Width = 960,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Stack(Orientation.Vertical, Ui.Text("Test the controller", 40, null, true, true), _name.At(0, 8), live, grid,
                    Ui.Text("The gray ring is the dead zone. Movement inside it is ignored.", 21, Theme.Faint).At(0, 26, h: HorizontalAlignment.Center)),
            };
            Children.Add(_card);
            _timer.Tick += (_, _) => Draw();
        }

        public override (PadButton, string)[] Hints => new[] { (PadButton.B, "Hold to close") };
        public override void Shown() { _card.Zoom(0.94, 1, 1, 340); Draw(); _timer.Start(); }
        public override void Hidden() => _timer.Stop();

        FrameworkElement Stick(int i)
        {
            var g = new Grid { Width = Dial, Height = Dial, Margin = new Thickness(38, 0, 38, 0) };
            g.Children.Add(new Ellipse { Fill = Theme.Raised, Stroke = Theme.Line, StrokeThickness = 3 });
            _zones[i] = new Ellipse { Stroke = Theme.Faint, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _dots[i] = new Ellipse { Width = 34, Height = 34, Fill = Theme.Text, RenderTransform = new TranslateTransform() };
            g.Children.Add(_zones[i]);
            g.Children.Add(_dots[i]);
            return g;
        }

        FrameworkElement Trigger(int i, PadButton b)
        {
            _fills[i] = new Border { Background = Theme.Text, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Bottom };
            var bar = new Grid { Width = 24, Height = Dial - 60, HorizontalAlignment = HorizontalAlignment.Center };
            bar.Children.Add(new Border { Background = Theme.Raised, CornerRadius = new CornerRadius(12) });
            bar.Children.Add(_fills[i]);
            return Ui.Stack(Orientation.Vertical, bar, new PadGlyph(b, 44).At(0, 14, h: HorizontalAlignment.Center));
        }

        void Draw()
        {
            var s = App.Input.LastState;
            var pad = App.Input.Active;
            _name.Text = pad == null ? "No controller connected" : pad.Name + (s.Battery >= 0 ? $"  ·  battery {s.Battery}%{(s.Charging ? ", charging" : "")}" : "");
            for (int i = 0; i < Shown_.Length; i++) _buttons[i].Opacity = (s.Buttons & Shown_[i]) != 0 ? 1 : 0.28;
            Place(0, s.LX, s.LY);
            Place(1, s.RX, s.RY);
            _fills[0].Height = (Dial - 60) * s.L2;
            _fills[1].Height = (Dial - 60) * s.R2;

            var back = Glyphs.Swapped ? PadButton.A : PadButton.B;
            if ((s.Buttons & back) == 0) _backSince = 0;
            else if (_backSince == 0) _backSince = PadLounge.Core.Clock.Ms;
            else if (PadLounge.Core.Clock.Ms - _backSince > 800) Shell.CloseModal(this);
        }

        void Place(int i, float x, float y)
        {
            var reach = (Dial - 34) / 2;
            var t = (TranslateTransform)_dots[i].RenderTransform;
            t.X = x * reach;
            t.Y = -y * reach;
            _zones[i].Width = _zones[i].Height = 34 + App.Settings.DeadZone / 100.0 * reach * 2;
        }

        /// <summary>A press from the real controller is only shown. Escape or a click on the hint closes at once.</summary>
        public override bool OnPad(PadButton b, bool repeat) =>
            b != PadButton.B || (App.Input.LastState.Buttons & (Glyphs.Swapped ? PadButton.A : PadButton.B)) != 0;
    }
}
