using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PadLounge.Input;
using PadLounge.Library;

namespace PadLounge.UI
{
    /// <summary>The first page: a row of recent games or apps, the selected one's artwork, and what you can do with it.</summary>
    internal sealed class HomeScreen : Screen
    {
        enum Zone { Top, Tiles, Actions }

        const double Side = 67;
        readonly TileRow _row;
        readonly TabLine _tabs;
        readonly PillRow _shortcuts = new(), _actions = new();
        readonly TextBlock _label = Ui.Text("", 29);
        readonly Grid _title = new() { Height = 178, HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock _info = Ui.Text("", 24);
        readonly StackPanel _cards = new() { Orientation = Orientation.Horizontal, Height = 155 };
        readonly StackPanel _details;
        readonly DispatcherTimer _settle;
        readonly string[] _lastId = new string[2];
        string _described;
        ItemKind _kind;
        Zone _zone = Zone.Tiles;

        public HomeScreen(LoungeApp app) : base(app)
        {
            _tabs = new TabLine(new[] { "Games", "Apps" }, i => SetKind((ItemKind)i));
            Children.Add(_tabs);

            _shortcuts.Set(0,
                new Pill(Icon.Search, null, height: 54) { Invoke = OpenSearch },
                new Pill(Icon.Windows, null, height: 54) { Invoke = App.ShowSwitcher },
                new Pill(Icon.Settings, null, height: 54) { Invoke = () => { Sfx.Select(); Shell.Open(new SettingsScreen(App)); } },
                new Pill(Icon.Power, null, height: 54) { Invoke = () => Shell.OpenModal(PowerMenu.Create(App)) });
            Children.Add(_shortcuts.At(0, 64, 14, 0, HorizontalAlignment.Right));

            _row = new TileRow(app.Art);
            _row.SelectionChanged += () => Describe(true);
            _row.Invoked += Primary;
            Children.Add(_row.At(Side, 138, h: HorizontalAlignment.Stretch));
            _label.MaxWidth = 900;
            Children.Add(_label.At(Side + TileRow.Large + 21, 290));

            _details = Ui.Stack(Orientation.Vertical, _title, _info.At(2, 26), _actions.At(0, 24), _cards.At(0, 32));
            Children.Add(_details.At(Side + 2, 0, 0, 126, v: VerticalAlignment.Bottom));

            // While the row is moving there is nothing to read, so the details come back once it settles.
            _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };
            _settle.Tick += (_, _) => FillDetails(true);

            _kind = app.Library.All(ItemKind.Game).Count > 0 ? ItemKind.Game : ItemKind.App;
            Load();
        }

        public override double BackdropStrength => 1;

        public override (PadButton, string)[] Hints
        {
            get
            {
                var game = _kind == ItemKind.Game;
                var list = new List<(PadButton, string)> { (PadButton.Y, "Search") };
                if (Item != null) list.Add((PadButton.Menu, game ? "Game options" : "App options"));
                list.Add(game ? (PadButton.R1, "Next tab") : (PadButton.L1, "Prev tab"));
                list.Add((PadButton.A, _zone == Zone.Tiles ? Verb(Item) : "Select"));
                if (_zone != Zone.Tiles || _row.Index != 0) list.Add((PadButton.B, "Back"));
                return list.ToArray();
            }
        }

        public override string Focused => _zone + ": " + (Item?.Name ?? "Library");

        LibraryItem Item => _row.Selected;
        static string Verb(LibraryItem item) => item == null ? "Open" : item.Running ? "Resume" : item.Kind == ItemKind.Game ? "Play" : "Open";

        // ---- Content ---------------------------------------------------------------------------------------------

        void Load()
        {
            _tabs.Mark((int)_kind, 0);
            _row.SetItems(App.Library.HomeRow(_kind, TileRow.Fill((Shell?.Stage.StageWidth ?? 1920) - Side)), _lastId[(int)_kind]);
            Describe(false);
        }

        public override void Refresh()
        {
            if (_lastId[(int)_kind] == null && _kind == ItemKind.App && App.Library.All(ItemKind.Game).Count > 0) _kind = ItemKind.Game;
            Load();
            SetZone(_zone);
        }

        public override void Shown() => Refresh();

        public override void Arrive()
        {
            _row.Arrive();
            _tabs.Enter(0, -26, 620, 120);
            _shortcuts.Enter(0, -26, 620, 200);
            _label.Enter(-20, 0, 620, 320);
            FillDetails(true, 260);
        }

        void SetKind(ItemKind kind)
        {
            if (kind == _kind) { Sfx.Edge(); return; }
            _kind = kind;
            Sfx.Select();
            Load();
            _tabs.Mark((int)_kind, 200);
            SetZone(Zone.Tiles);
            _row.Arrive(kind == ItemKind.App ? 90 : -90);
            FillDetails(true, 60);
        }

        void Describe(bool moved)
        {
            var item = Item;
            var before = _lastId[(int)_kind];
            var places = moved ? _row.LastStep : 0;
            if (item != null) _lastId[(int)_kind] = item.Id;
            Shell?.Backdrop.Set(item, Math.Sign(places));
            _label.Text = item?.Name ?? "Library";
            if (moved)
            {
                _label.Enter(Math.Sign(places) * 24, 0, 420);
                _details.Fade(0, 90);
                _settle.Stop();
                _settle.Start();
            }
            else FillDetails(false);
            Shell?.UpdateHints();
        }

        /// <summary>Everything under the row. When it is a different item, the parts arrive one after another.</summary>
        void FillDetails(bool arrive, int delay = 0)
        {
            _settle.Stop();
            var item = Item;
            _title.Children.Clear();
            _cards.Children.Clear();
            _details.Jump(OpacityProperty, 1);

            if (item == null)
            {
                var count = App.Library.All(_kind).Count;
                _title.Children.Add(BigTitle("Library"));
                _info.Text = count > 0 ? $"All {count} {(_kind == ItemKind.Game ? "games" : "apps")} on this PC"
                    : App.Library.Scanning ? "Looking for games and apps…"
                    : "Nothing here yet. Install a game from Steam, Epic Games, GOG, Ubisoft or Xbox, or add a program in Settings.";
                _actions.Set(0, new Pill(Icon.Library, "Open library", true) { Invoke = OpenLibrary });
            }
            else
            {
                if (item.Logo != null)
                {
                    var logo = new Image { MaxWidth = 430, MaxHeight = 170, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 0) };
                    RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
                    var name = BigTitle(item.Name);
                    name.Visibility = Visibility.Hidden;
                    _title.Children.Add(logo);
                    _title.Children.Add(name);
                    App.Art.GetFile(item.Logo, 640, a => { if (a != null) logo.Source = a.Image; else name.Visibility = Visibility.Visible; });
                }
                else _title.Children.Add(BigTitle(item.Name));

                _info.Text = string.Join("  ·  ", Summary(item));
                _actions.Set(_described == item.Id ? _actions.Index : 0,
                    new Pill(Icon.PlaySolid, Verb(item), true) { Invoke = Primary },
                    item.Running ? new Pill(Icon.Close, "Close") { Invoke = () => App.CloseItem(item) } : null,
                    new Pill(Icon.More, null) { Invoke = OpenOptions });
                foreach (var card in FactCards.For(item, arrive ? delay + 420 : -1)) _cards.Children.Add(card);
            }
            _described = item?.Id;
            _actions.Focus(_zone == Zone.Actions);
            if (!arrive) return;
            _title.Enter(0, 26, 620, delay);
            _info.Enter(0, 22, 620, delay + 60);
            _actions.Enter(0, 22, 620, delay + 110);
            for (int i = 0; i < _cards.Children.Count; i++) ((FrameworkElement)_cards.Children[i]).Enter(46, 0, 680, delay + 170 + i * 60);
        }

        static IEnumerable<string> Summary(LibraryItem item)
        {
            if (item.Running) yield return "Running now";
            else if (item.LastPlayed > 0)
            {
                var when = Library.Describe.LastPlayed(item.LastPlayed, DateTime.Now);
                yield return (item.Kind == ItemKind.Game ? "Played " : "Opened ") + (when is "Today" or "Yesterday" ? when.ToLowerInvariant() : when);
            }
            else yield return item.Kind == ItemKind.Game ? "Not played yet" : "Installed";
            if (item.Kind == ItemKind.Game && Library.Describe.PlayTime(item.PlaySeconds) is { Length: > 0 } t) yield return t + " played";
            if (item.Source != "Windows") yield return item.Source;
        }

        static TextBlock BigTitle(string text)
        {
            var t = Ui.Text(text, text.Length > 28 ? 52 : 64, null, true, true).At(0, v: VerticalAlignment.Bottom);
            t.MaxWidth = 1050;
            t.TextWrapping = TextWrapping.Wrap;
            t.MaxHeight = 176;
            return t;
        }

        // ---- Actions ---------------------------------------------------------------------------------------------

        void Primary() { if (Item == null) OpenLibrary(); else App.Open(Item); }
        void OpenLibrary() { Sfx.Select(); Shell.Open(new LibraryScreen(App, _kind)); }
        void OpenSearch() { Sfx.Select(); Shell.Open(new SearchScreen(App)); }
        void OpenOptions() { if (Item != null) Shell.OpenModal(ItemMenu.Create(App, Item)); }

        public override void Launching(bool on) => _row.Pop(on);

        void SetZone(Zone zone)
        {
            if (zone == Zone.Actions && _settle.IsEnabled) FillDetails(true);
            _zone = zone;
            _row.Focus(zone == Zone.Tiles);
            _shortcuts.Focus(zone == Zone.Top);
            _actions.Focus(zone == Zone.Actions);
            Shell?.UpdateHints();
        }

        public override bool OnPad(PadButton b, bool repeat)
        {
            if (b is PadButton.Left or PadButton.Right)
            {
                var step = b == PadButton.Left ? -1 : 1;
                var moved = _zone == Zone.Tiles ? _row.Move(step) : _zone == Zone.Top ? _shortcuts.Move(step) : _actions.Move(step);
                if (moved) Sfx.Move(); else if (!repeat) Sfx.Edge();
                return true;
            }
            if (repeat) return true;
            switch (b)
            {
                case PadButton.Up: case PadButton.Down:
                    var next = _zone + (b == PadButton.Up ? -1 : 1);
                    if (next < Zone.Top || next > Zone.Actions) { Sfx.Edge(); return true; }
                    Sfx.Move();
                    SetZone(next);
                    return true;
                case PadButton.A:
                    if (_zone == Zone.Tiles) Primary(); else if (_zone == Zone.Top) _shortcuts.Press(); else _actions.Press();
                    return true;
                case PadButton.B:
                    if (_zone != Zone.Tiles) { Sfx.Back(); SetZone(Zone.Tiles); }
                    else if (_row.Index != 0) { Sfx.Back(); _row.Select(0); }
                    return true;
                case PadButton.L1: SetKind(ItemKind.Game); return true;
                case PadButton.R1: SetKind(ItemKind.App); return true;
                case PadButton.Y: OpenSearch(); return true;
                case PadButton.X: case PadButton.Menu: OpenOptions(); return true;
            }
            return false;
        }
    }
}
