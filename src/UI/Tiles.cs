using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PadLounge.Core;
using PadLounge.Library;

namespace PadLounge.UI
{
    /// <summary>One game or app: its cover, or its icon on a plain dark card.</summary>
    internal sealed class Tile : Grid
    {
        public readonly LibraryItem Item;
        readonly FocusRing _ring;
        readonly ScaleTransform _scale = new(1, 1);
        readonly StackPanel _badges;

        /// <param name="item">Null draws the "open the library" tile.</param>
        public Tile(LibraryItem item, ArtService art, double width, double height, double radius = 14)
        {
            Item = item;
            Width = width; Height = height;
            RenderTransform = _scale;
            RenderTransformOrigin = new Point(0.5, 0.5);
            Background = Theme.Clear;

            var face = new Border { CornerRadius = new CornerRadius(radius), Background = item == null ? LibraryFace : IconFace };
            Children.Add(face);
            _badges = Ui.Stack(Orientation.Horizontal).At(10, 10);
            _ring = new FocusRing(radius, width < 100 ? 3 : 4, width < 100 ? 2.5 : 3.5);

            if (item == null) face.Child = Ui.Glyph(Icon.Library, height * 0.34);
            else
            {
                if (item.Cover != null) art.GetFile(item.Cover, 400, a => { if (a == null) ShowIcon(art, face); else ShowCover(a, face); });
                else ShowIcon(art, face);
                UpdateBadges();
            }
            Children.Add(_badges);
            Children.Add(_ring);
        }

        static readonly Brush LibraryFace = Theme.Solid(0x161C2B), IconFace = Theme.Solid(0x232833);

        /// <summary>Pictures that take a moment to load fade in; the ones already in memory are simply there.</summary>
        void Put(Border face, FrameworkElement picture)
        {
            face.Child = picture;
            if (!IsLoaded) return;
            picture.Jump(OpacityProperty, 0);
            picture.Fade(1, 220);
        }

        void ShowInitials(Border face)
        {
            var text = Ui.Text(Initials(Item.Name), Height * 0.26, Theme.Faint, true, true);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            Put(face, text);
        }

        void ShowCover(Art a, Border face)
        {
            var picture = new ImageBrush(a.Image) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            picture.Freeze();
            if (IsLoaded) Put(face, new Border { CornerRadius = face.CornerRadius, Background = picture });
            else face.Background = picture;
        }

        void ShowIcon(ArtService art, Border face)
        {
            if (string.IsNullOrEmpty(Item.IconSource)) { ShowInitials(face); return; }
            art.GetIcon(Item.IconSource, a =>
            {
                if (a == null) { ShowInitials(face); return; }
                var side = Math.Min(Width, Height) * 0.56;
                var image = new Image
                {
                    Source = a.Image, Width = side, Height = side, Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                Put(face, image);
            });
        }

        public void UpdateBadges()
        {
            _badges.Children.Clear();
            if (Item == null || Height < 100) return;       // no room for them on a small icon
            if (Item.Running) _badges.Children.Add(Badge(new Ellipse { Width = 11, Height = 11, Fill = Theme.Good }));
            if (Item.Meta.Pinned) _badges.Children.Add(Badge(Ui.Glyph(Icon.Pin, 13)));
        }

        static Border Badge(FrameworkElement content)
        {
            content.HorizontalAlignment = HorizontalAlignment.Center;
            content.VerticalAlignment = VerticalAlignment.Center;
            return new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Theme.Solid(0x05070B, 0.8), Child = content, Margin = new Thickness(0, 0, 6, 0) };
        }

        static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase) { "of", "the", "and", "a", "an", "in", "to", "for", "&" };

        public static string Initials(string name)
        {
            var words = name.Split(new[] { ' ', '-', ':', '_' }, StringSplitOptions.RemoveEmptyEntries)
                .Where((w, i) => i == 0 || !SmallWords.Contains(w)).ToArray();
            return words.Length == 0 ? "" : words.Length == 1 ? words[0].Substring(0, 1).ToUpper() : (words[0].Substring(0, 1) + words[1].Substring(0, 1)).ToUpper();
        }

        public void ShowRing(bool on, int ms = 140) => _ring.Set(on, ms);
        public void ScaleTo(double k, int ms = 420) { _scale.Glide(ScaleTransform.ScaleXProperty, k, ms); _scale.Glide(ScaleTransform.ScaleYProperty, k, ms); }
    }

    /// <summary>
    /// The home row. The selected tile is large and always stands at the left; the rest are small and run off the right edge,
    /// and the ones already passed slide out to the left.
    /// </summary>
    internal sealed class TileRow : Canvas
    {
        public const double Large = 196, Small = 131, Gap = 18, Lower = 8;
        const int SlideMs = 520;
        readonly ArtService _art;
        readonly List<Tile> _tiles = new();
        readonly List<TranslateTransform> _moves = new();
        bool _focused = true;

        public int Index { get; private set; }
        public LibraryItem Selected => Index < _tiles.Count ? _tiles[Index].Item : null;
        public bool OnLibraryTile => Index == _tiles.Count - 1;
        public event Action SelectionChanged;
        public event Action Invoked;

        /// <summary>How many items fill the row up to a library tile that is cut off by the screen's edge.</summary>
        public static int Fill(double width) => Math.Max(5, (int)((width - Large - Gap) / (Small + Gap)) + 1);

        public TileRow(ArtService art) { _art = art; Height = Large; ClipToBounds = false; }

        public void SetItems(List<LibraryItem> items, string keepId)
        {
            Children.Clear(); _tiles.Clear(); _moves.Clear();
            foreach (var item in items.Concat(new LibraryItem[] { null }))
            {
                var tile = new Tile(item, _art, Large, Large, 18) { RenderTransformOrigin = new Point(0, 0) };
                var move = new TranslateTransform();
                // Tiles are built at the large size and scaled down, so the selected one is always sharp.
                var holder = new Grid { RenderTransform = move };
                holder.Children.Add(tile);
                var index = _tiles.Count;
                tile.MouseLeftButtonUp += (_, _) => { if (Index == index) Invoked?.Invoke(); else Select(index); };
                Children.Add(holder);
                _tiles.Add(tile); _moves.Add(move);
            }
            var at = keepId == null ? 0 : items.FindIndex(i => i.Id == keepId);
            Index = Math.Max(0, at);
            Arrange(0);
        }

        double Offset(int i) => (i - Index) * (Small + Gap) + (i > Index ? Large - Small : 0);

        void Arrange(int ms)
        {
            for (int i = 0; i < _tiles.Count; i++)
            {
                _moves[i].Glide(TranslateTransform.XProperty, Offset(i), ms);
                _moves[i].Glide(TranslateTransform.YProperty, i == Index ? 0 : Lower, ms);
                _tiles[i].ScaleTo(i == Index ? 1 : Small / Large, ms);
                // At once when the row is rebuilt, so the ring doesn't blink each time the library changes.
                _tiles[i].ShowRing(i == Index && _focused, ms == 0 ? 0 : 160);
            }
        }

        /// <summary>The whole row flies in from the right, each tile a little after the one before it.</summary>
        public void Arrive(double from = 140)
        {
            if (Theme.ReduceMotion) return;
            for (int i = 0; i < _tiles.Count; i++)
            {
                var place = Math.Max(0, i - Index);
                if (place > 14) break;
                _moves[i].Jump(TranslateTransform.XProperty, Offset(i) + from + place * 26);
                _moves[i].Glide(TranslateTransform.XProperty, Offset(i), 640, null, place * 18);
                Children[i].Jump(OpacityProperty, 0);
                Children[i].Fade(1, 260, null, place * 18);
            }
        }

        public void Focus(bool on) { _focused = on; if (_tiles.Count > 0) _tiles[Index].ShowRing(on); }

        /// <summary>How far, and which way, the selection last moved.</summary>
        public int LastStep { get; private set; }

        public void Select(int index)
        {
            index = MathX.Clamp(index, 0, _tiles.Count - 1);
            LastStep = index - Index;
            Index = index;
            Arrange(SlideMs);
            SelectionChanged?.Invoke();
        }

        public bool Move(int step)
        {
            var next = MathX.Clamp(Index + step, 0, _tiles.Count - 1);
            if (next == Index) return false;
            Select(next);
            return true;
        }

        /// <summary>The selected tile swells towards the viewer as its game starts.</summary>
        public void Pop(bool on)
        {
            if (Index >= _tiles.Count) return;
            _tiles[Index].ShowRing(!on && _focused);
            _tiles[Index].ScaleTo(on ? 1.3 : 1, on ? 700 : 0);
        }

        public void UpdateBadges() { foreach (var t in _tiles) t.UpdateBadges(); }
    }

    /// <summary>A scrolling grid that only creates the tiles near the visible area, so large libraries stay fast.</summary>
    internal sealed class TileGrid : Grid
    {
        readonly ArtService _art;
        readonly Canvas _canvas = new();
        readonly TranslateTransform _scroll = new();
        readonly Dictionary<int, FrameworkElement> _live = new();
        readonly double _gap;
        List<LibraryItem> _items = new();
        double _tileW, _tileH, _offset;
        bool _focused = true;

        public int Columns { get; private set; } = 1;
        public int Index { get; private set; }
        public int Count => _items.Count;
        public LibraryItem Selected => Index >= 0 && Index < _items.Count ? _items[Index] : null;
        public event Action SelectionChanged;
        public event Action Invoked;
        const double LabelHeight = 58, Inset = 24;
        /// <summary>Tiles that scroll out at the top melt into the page instead of being cut off.</summary>
        readonly Border _edge = new() { Height = 34, VerticalAlignment = VerticalAlignment.Top, Background = Melt(), Opacity = 0, IsHitTestVisible = false };

        static Brush Melt()
        {
            var b = new LinearGradientBrush(Backdrop.At(0.14), Theme.Alpha(Backdrop.At(0.14), 0), 90);
            b.Freeze();
            return b;
        }

        public TileGrid(ArtService art, double gap = 28)
        {
            _art = art; _gap = gap;
            _canvas.RenderTransform = _scroll;
            _canvas.HorizontalAlignment = HorizontalAlignment.Left;
            _canvas.VerticalAlignment = VerticalAlignment.Top;
            Children.Add(_canvas);
            Children.Add(_edge);
            ClipToBounds = true;
            Background = Theme.Clear;
            SizeChanged += (_, _) => { Reveal(0); Realise(); };
            MouseWheel += (_, e) => ScrollTo(_offset - e.Delta * 1.4);
        }

        public void SetItems(List<LibraryItem> items, int columns, double tileW, double tileH, string keepId = null)
        {
            foreach (var e in _live.Values) _canvas.Children.Remove(e);
            _live.Clear();
            _items = items; Columns = Math.Max(1, columns); _tileW = tileW; _tileH = tileH;
            var at = keepId == null ? 0 : items.FindIndex(i => i.Id == keepId);
            Index = Math.Max(0, at);
            _offset = 0;
            _scroll.Jump(TranslateTransform.YProperty, 0);
            Reveal(0);
            Realise();
        }

        double RowHeight => _tileH + LabelHeight + _gap;
        Rect Slot(int i) => new(Inset + i % Columns * (_tileW + _gap), Inset + i / Columns * RowHeight, _tileW, _tileH);

        void Realise()
        {
            if (_items.Count == 0 || ActualHeight < 1) return;
            // Cover both where the grid is now and where it is scrolling to.
            double from = Math.Min(_offset, -_scroll.Y), to = Math.Max(_offset, -_scroll.Y) + ActualHeight;
            int first = Math.Max(0, (int)(from / RowHeight) - 1) * Columns, last = Math.Min(_items.Count, ((int)(to / RowHeight) + 2) * Columns);
            foreach (var gone in _live.Keys.Where(i => i < first || i >= last).ToList()) { _canvas.Children.Remove(_live[gone]); _live.Remove(gone); }
            for (int i = first; i < last; i++)
            {
                if (_live.ContainsKey(i)) continue;
                var slot = Slot(i);
                var index = i;
                var tile = new Tile(_items[i], _art, _tileW, _tileH, 14);
                var label = Ui.Text(_items[i].Name, 19, Theme.Dim).At(0, _tileH + 14);
                label.Width = _tileW;
                label.TextAlignment = TextAlignment.Center;
                var cell = new Grid { Width = _tileW, Height = _tileH + LabelHeight, Background = Theme.Clear };
                tile.VerticalAlignment = VerticalAlignment.Top;
                cell.Children.Add(tile);
                cell.Children.Add(label);
                cell.MouseLeftButtonUp += (_, _) => { if (Index == index && _focused) Invoked?.Invoke(); else Select(index); };
                Canvas.SetLeft(cell, slot.X); Canvas.SetTop(cell, slot.Y);
                _canvas.Children.Add(cell);
                _live[i] = cell;
                Mark(i, i == Index && _focused);
            }
        }

        void Mark(int i, bool on)
        {
            if (!_live.TryGetValue(i, out var e)) return;
            var cell = (Grid)e;
            var tile = (Tile)cell.Children[0];
            tile.ShowRing(on);
            // Large covers and small icons grow by the same few units; the name makes room.
            tile.ScaleTo(on ? 1 + 16 / Math.Max(_tileW, _tileH) : 1, 360);
            var label = (TextBlock)cell.Children[1];
            label.Foreground = on ? Theme.Text : Theme.Dim;
            if (label.RenderTransform is not TranslateTransform drop || drop.IsFrozen) label.RenderTransform = drop = new TranslateTransform();
            drop.Glide(TranslateTransform.YProperty, on ? 9 : 0, 360);
            Panel.SetZIndex(cell, on ? 1 : 0);
        }

        public void Focus(bool on) { _focused = on; Mark(Index, on); }

        public void Select(int index)
        {
            Mark(Index, false);
            Index = MathX.Clamp(index, 0, _items.Count - 1);
            Reveal(440);
            Realise();
            Mark(Index, _focused);
            SelectionChanged?.Invoke();
        }

        void Reveal(int ms)
        {
            if (_items.Count == 0 || ActualHeight < 1) return;
            var slot = Slot(Index);
            var view = Math.Max(RowHeight, ActualHeight);
            var top = slot.Y - Inset - RowHeight * 0.35;
            var bottom = slot.Y + RowHeight * 1.2 - view;
            var target = _offset;
            if (top < target) target = top;
            if (bottom > target) target = bottom;
            ScrollTo(target, ms);
        }

        void ScrollTo(double offset, int ms = 440)
        {
            var rows = (_items.Count + Columns - 1) / Columns;
            _offset = MathX.Clamp(offset, 0, Math.Max(0, rows * RowHeight + Inset * 2 - ActualHeight));
            Realise();
            _edge.Fade(_offset > 1 ? 1 : 0, Math.Min(ms, 200));
            _scroll.Glide(TranslateTransform.YProperty, -_offset, ms, Realise);
        }

        /// <summary>The tiles come in one after another, from the side when the list was switched and from below otherwise.</summary>
        public void Arrive(double from)
        {
            foreach (var e in _live)
            {
                var slot = Slot(e.Key);
                if (slot.Y - _offset > ActualHeight) continue;
                var column = from < 0 ? Columns - 1 - e.Key % Columns : e.Key % Columns;
                e.Value.Enter(from, from == 0 ? 60 : 0, 520, (int)((slot.Y - _offset) / RowHeight * 70) + column * 26);
            }
        }

        /// <summary>Moves the selection. False when there is nothing further that way.</summary>
        public bool Move(int dx, int dy)
        {
            if (_items.Count == 0) return false;
            int column = Index % Columns, row = Index / Columns, rows = (_items.Count + Columns - 1) / Columns;
            if (dx < 0 && column == 0 || dx > 0 && (column == Columns - 1 || Index == _items.Count - 1)) return false;
            if (dy < 0 && row == 0 || dy > 0 && row == rows - 1) return false;
            Select(Math.Min(_items.Count - 1, Index + dx + dy * Columns));
            return true;
        }

        public void Page(int direction)
        {
            var rows = Math.Max(1, (int)(ActualHeight / RowHeight));
            Select(Index + direction * rows * Columns);
        }

        public void UpdateBadges() { foreach (var e in _live.Values) ((Tile)((Grid)e).Children[0]).UpdateBadges(); }
    }
}
