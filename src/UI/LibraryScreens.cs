using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PadLounge.Input;
using PadLounge.Library;

namespace PadLounge.UI
{
    /// <summary>Everything installed, as a grid you can sort and page through.</summary>
    internal sealed class LibraryScreen : Screen
    {
        const double Side = 67, Gap = 26;
        static readonly string[] Tabs = { "Games", "Apps", "Hidden" };
        static readonly string[] Sorts = { "By name", "Recent first", "Most played first", "Largest first" };
        static int _sort;

        readonly TabLine _tabs;
        readonly TextBlock _count = Ui.Text("", 24, Theme.Dim), _empty = Ui.Text("", 28, Theme.Dim);
        readonly TileGrid _grid;
        int _tab;
        bool _seen;

        public LibraryScreen(LoungeApp app, ItemKind kind, bool hidden = false) : base(app)
        {
            _tab = hidden ? 2 : (int)kind;
            _tabs = new TabLine(Tabs, SetTab);
            _tabs.Mark(_tab, 0);
            Children.Add(_tabs);
            Children.Add(_count.At(0, 74, Side, 0, HorizontalAlignment.Right));
            _grid = new TileGrid(app.Art, Gap);
            _grid.SelectionChanged += () => Shell.Backdrop.Set(_grid.Selected);
            _grid.Invoked += OpenSelected;
            Children.Add(_grid.At(Side - 24, 136, Side - 24, 58, HorizontalAlignment.Stretch, VerticalAlignment.Stretch));
            _empty.TextWrapping = TextWrapping.Wrap;
            _empty.MaxWidth = 900;
            Children.Add(_empty.At(Side + 2, 176));
        }

        public override string Focused => _grid.Selected?.Name ?? "";

        public override (PadButton, string)[] Hints => _grid.Count == 0 ? new[] { (PadButton.Y, "Search"), (PadButton.B, "Back") } : new[]
        {
            (PadButton.L2, ""), (PadButton.R2, "Page"), (PadButton.X, "Sort"), (PadButton.Y, "Search"), (PadButton.Menu, "Options"),
            (PadButton.A, _grid.Selected?.Running == true ? "Resume" : _tab == 0 ? "Play" : "Open"), (PadButton.B, "Back"),
        };

        public override void Shown()
        {
            Load(_grid.Selected?.Id);
            if (_seen) return;
            _seen = true;
            _grid.Arrive(0);
        }
        public override void Refresh() => Load(_grid.Selected?.Id);

        void SetTab(int tab)
        {
            tab = (tab + Tabs.Length) % Tabs.Length;
            if (tab == _tab) return;
            var direction = Math.Sign(tab - _tab);
            _tab = tab;
            Sfx.Select();
            Load(null);
            _tabs.Mark(tab, 200);
            _grid.Arrive(direction * 90);
        }

        void Load(string keep)
        {
            var items = _tab == 2 ? App.Library.Hidden() : App.Library.All((ItemKind)_tab);
            items = _sort switch
            {
                1 => items.OrderByDescending(i => i.LastPlayed).ToList(),
                2 => items.OrderByDescending(i => i.PlaySeconds).ToList(),
                3 => items.OrderByDescending(i => i.SizeBytes).ToList(),
                _ => items,
            };
            _count.Text = items.Count == 0 ? "" : items.Count + (_tab == 0 ? items.Count == 1 ? " game" : " games" : _tab == 1 ? items.Count == 1 ? " app" : " apps" : " hidden") + "  ·  " + Sorts[_sort];
            _empty.Text = items.Count > 0 ? "" : _tab == 2 ? "Nothing is hidden. To hide something, open its options and choose Hide."
                : App.Library.Scanning ? "Looking for games and apps…" : "Nothing found. You can add a program yourself in Settings, under Library.";

            // Games have tall covers, apps have square icons.
            var wide = Shell.Stage.StageWidth - Side * 2;
            var target = _tab == 0 ? 236.0 : 196.0;
            var columns = Math.Max(3, (int)((wide + Gap) / (target + Gap)));
            var width = Math.Floor((wide - (columns - 1) * Gap) / columns);
            _grid.SetItems(items, columns, width, _tab == 0 ? Math.Floor(width * 1.5) : width, keep);
            Shell.Backdrop.Set(_grid.Selected);
            if (Shell.Page == this) Shell.UpdateHints();
        }

        void OpenSelected() { if (_grid.Selected != null) App.Open(_grid.Selected); }

        public override bool OnPad(PadButton b, bool repeat)
        {
            int dx = b == PadButton.Left ? -1 : b == PadButton.Right ? 1 : 0, dy = b == PadButton.Up ? -1 : b == PadButton.Down ? 1 : 0;
            if (dx != 0 || dy != 0)
            {
                if (_grid.Move(dx, dy)) Sfx.Move(); else if (!repeat) Sfx.Edge();
                return true;
            }
            switch (b)
            {
                case PadButton.L2: case PadButton.R2: if (_grid.Count > 0) { _grid.Page(b == PadButton.L2 ? -1 : 1); Sfx.Move(); } return true;
            }
            if (repeat) return false;
            switch (b)
            {
                case PadButton.A: OpenSelected(); return true;
                case PadButton.L1: SetTab(_tab - 1); return true;
                case PadButton.R1: SetTab(_tab + 1); return true;
                case PadButton.X: _sort = (_sort + 1) % Sorts.Length; Sfx.Select(); Load(null); _grid.Arrive(0); return true;
                case PadButton.Y: Sfx.Select(); Shell.Open(new SearchScreen(App)); return true;
                case PadButton.Menu: if (_grid.Selected != null) Shell.OpenModal(ItemMenu.Create(App, _grid.Selected)); return true;
            }
            return false;
        }
    }

    /// <summary>Type on the left, results on the right.</summary>
    internal sealed class SearchScreen : Screen, IKeySink
    {
        readonly KeyboardPanel _keys;
        readonly TileGrid _grid;
        readonly TextBlock _query = Ui.Text("", 28, null, true), _heading = Ui.Text("", 28, null, true, true), _status = Ui.Text("", 24, Theme.Dim);
        readonly Border _caret = new() { Width = 2, Height = 32, Background = Theme.Text, Margin = new Thickness(3, 0, 0, 0) };
        const double Side = 67, Scale = 0.76, Apart = 60, Gap = 24;
        readonly Border _field;
        string _text = "";
        int _at;
        bool _onResults;

        public SearchScreen(LoungeApp app) : base(app)
        {
            var line = Ui.Stack(Orientation.Horizontal, Ui.Glyph(Icon.Search, 24, Theme.Dim).At(0, 2, 18, 0, v: VerticalAlignment.Center), _query.At(v: VerticalAlignment.Center), _caret.At(3, 2, 0, 0, v: VerticalAlignment.Center));
            _field = new Border { Width = KeyboardPanel.PanelWidth * Scale, Height = 66, CornerRadius = new CornerRadius(33), Background = Theme.Glass, Padding = new Thickness(26, 0, 26, 3), Child = line, ClipToBounds = true };
            Children.Add(_field.At(Side, 176));
            _keys = new KeyboardPanel(this, app.Settings.KeyboardLayout, false) { LayoutTransform = new System.Windows.Media.ScaleTransform(Scale, Scale) };
            Children.Add(_keys.At(Side, 272));
            Children.Add(Ui.Text("Search", 33, null, true, true).At(Side + 2, 68));
            var left = Side + KeyboardPanel.PanelWidth * Scale + Apart;
            _status.TextWrapping = TextWrapping.Wrap;
            Children.Add(_heading.At(left, 72));
            Children.Add(_status.At(left, 176, Side));
            _grid = new TileGrid(app.Art, Gap);
            _grid.Invoked += () => App.Open(_grid.Selected);
            _grid.SelectionChanged += () => { if (!_onResults) Zone(true); };
            Children.Add(_grid.At(left - 24, 136, Side - 24, 58, HorizontalAlignment.Stretch, VerticalAlignment.Stretch));
        }

        public override (PadButton, string)[] Hints => _onResults
            ? new[] { (PadButton.Menu, "Options"), (PadButton.A, "Open"), (PadButton.B, "Keyboard") }
            : new[] { (PadButton.View, "Symbols"), (PadButton.R2, "Results"), (PadButton.X, "Delete"), (PadButton.Y, "Space"), (PadButton.A, "Type"), (PadButton.B, "Back") };

        public override void Shown() { Shell.Backdrop.Set(null); Zone(_onResults && _grid.Count > 0); Search(); }
        public override void Refresh() => Search();

        void Search()
        {
            var results = _text.Trim().Length == 0
                ? App.Library.HomeRow(ItemKind.Game, 6).Concat(App.Library.HomeRow(ItemKind.App, 6)).ToList()
                : App.Library.Search(_text.Trim(), 40);
            _query.Text = _text.Length == 0 ? "Games and apps" : _text;
            _query.Foreground = _text.Length == 0 ? Theme.Dim : Theme.Text;
            _heading.Text = _text.Trim().Length == 0 ? "Recently used" : "Results";
            _caret.Visibility = _text.Length > 0 && _at == _text.Length ? Visibility.Visible : Visibility.Collapsed;
            _status.Text = results.Count == 0 ? $"No games or apps match “{_text.Trim()}”." : "";
            var wide = Shell.Stage.StageWidth - Side * 2 - KeyboardPanel.PanelWidth * Scale - Apart;
            var columns = Math.Max(2, (int)((wide + Gap) / (178 + Gap)));
            var size = Math.Floor((wide - (columns - 1) * Gap) / columns);
            _grid.SetItems(results, columns, size, size, _onResults ? _grid.Selected?.Id : null);
            _grid.Focus(_onResults);
            if (results.Count == 0 && _onResults) Zone(false);
        }

        void Zone(bool results)
        {
            _onResults = results;
            _keys.Focus(!results);
            _grid.Focus(results);
            if (Shell?.Page == this) Shell.UpdateHints();
        }

        // Keyboard
        public void Type(string text) { _text = _text.Insert(_at, text); _at += text.Length; Search(); }
        public void Backspace() { if (_at == 0) return; _text = _text.Remove(--_at, 1); Search(); }
        public void MoveCaret(int step) { _at = Math.Max(0, Math.Min(_text.Length, _at + step)); Search(); }
        public void Enter(bool done) { if (_grid.Count > 0) Zone(true); }
        public void Command(ushort vk, ushort[] modifiers) { }
        public void CloseKeyboard() => Shell.Back();

        public override bool OnText(string text)
        {
            if (_onResults) Zone(false);
            if (text == null) Backspace(); else Type(text);
            return true;
        }

        public override bool OnPad(PadButton b, bool repeat)
        {
            if (!_onResults)
            {
                if (b == PadButton.Right && _keys.AtRightEdge && _grid.Count > 0) { if (!repeat) { Sfx.Move(); Zone(true); } return true; }
                return _keys.OnPad(b, repeat);
            }
            int dx = b == PadButton.Left ? -1 : b == PadButton.Right ? 1 : 0, dy = b == PadButton.Up ? -1 : b == PadButton.Down ? 1 : 0;
            if (dx != 0 || dy != 0)
            {
                if (_grid.Move(dx, dy)) Sfx.Move();
                else if (dx < 0 && !repeat) { Sfx.Move(); Zone(false); }
                else if (!repeat) Sfx.Edge();
                return true;
            }
            if (repeat) return false;
            switch (b)
            {
                case PadButton.A: App.Open(_grid.Selected); return true;
                case PadButton.B: Sfx.Back(); Zone(false); return true;
                case PadButton.Menu: Shell.OpenModal(ItemMenu.Create(App, _grid.Selected)); return true;
            }
            return false;
        }
    }
}
