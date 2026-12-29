using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PadLounge.Core;
using PadLounge.Input;

namespace PadLounge.UI
{
    /// <summary>One line in a menu. Which parts are filled in decides whether it is a command, a switch, a choice or a slider.</summary>
    internal sealed class Row
    {
        public string Icon, Title, Detail;
        public PadButton Button;             // shows a controller button in place of the icon
        public Func<string> Value;
        public Func<bool> On;                // a switch
        public Func<double> Level;           // a bar, 0 to 1
        public Func<Color> Swatch;
        public Action Invoke;
        public Action<int> Adjust;           // left and right
        public bool Danger, Heading;

        public static Row Section(string title) => new() { Title = title, Heading = true };

        public static Row Switch(string icon, string title, string detail, Func<bool> get, Action<bool> set) =>
            new() { Icon = icon, Title = title, Detail = detail, On = get, Invoke = () => set(!get()) };

        public static Row Slider(string icon, string title, string detail, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> label = null) => new()
        {
            Icon = icon, Title = title, Detail = detail,
            Value = () => label == null ? get().ToString() : label(get()),
            Level = () => (get() - min) / (double)(max - min),
            Adjust = d => set(MathX.Clamp(get() + d * step, min, max)),
        };

        public static Row Choice(string icon, string title, string detail, IList<string> options, Func<string> get, Action<string> set, Func<string, string> label = null) => new()
        {
            Icon = icon, Title = title, Detail = detail,
            Value = () => label == null ? get() : label(get()),
            Adjust = d => set(options[(options.IndexOf(get()) + d + options.Count) % options.Count]),
        };
    }

    /// <summary>A vertical list driven by up, down, left, right and confirm.</summary>
    internal sealed class ListMenu : Grid
    {
        readonly StackPanel _panel = new();
        readonly TranslateTransform _scroll = new();
        readonly List<(Row Row, Border Face, FocusRing Ring, Grid Side)> _rows = new();
        bool _focused = true;
        double _offset;

        public int Index { get; private set; } = -1;
        public Row Selected => Index >= 0 ? _rows[Index].Row : null;
        /// <summary>Shows which row is chosen even while another list has the focus.</summary>
        public bool KeepMark;
        public event Action SelectionChanged;

        public ListMenu()
        {
            ClipToBounds = true;
            Background = Theme.Clear;
            _panel.RenderTransform = _scroll;
            _panel.VerticalAlignment = VerticalAlignment.Top;
            // A canvas lets the list be taller than the space it scrolls in.
            var canvas = new Canvas();
            canvas.Children.Add(_panel);
            Children.Add(canvas);
            SizeChanged += (_, e) => { _panel.Width = e.NewSize.Width; Reveal(0); };
            MouseWheel += (_, e) => ScrollTo(_offset - e.Delta, 120);
        }

        public void SetRows(IEnumerable<Row> rows, int keepIndex = -1)
        {
            _panel.Children.Clear();
            _rows.Clear();
            var all = rows.ToList();
            // A heading with nothing under it says nothing, so leave it out.
            for (int i = 0; i < all.Count; i++) if (!all[i].Heading || i + 1 < all.Count && !all[i + 1].Heading) Add(all[i]);
            Index = -1;
            var start = keepIndex >= 0 ? Math.Min(keepIndex, _rows.Count - 1) : 0;
            while (start < _rows.Count && _rows[start].Row.Heading) start++;
            if (start < _rows.Count) Index = start;
            _panel.UpdateLayout();
            Mark(true);
            Reveal(0);
        }

        void Add(Row row)
        {
            if (row.Heading)
            {
                var heading = Ui.Text(row.Title, 20, Theme.Dim, true).At(24, _rows.Count == 0 ? 6 : 34, 0, 12);
                _panel.Children.Add(heading);
                _rows.Add((row, null, null, null));
                return;
            }

            var grid = Ui.Columns(new GridLength(64), Ui.Star, GridLength.Auto);
            var colour = row.Danger ? Theme.Danger : Theme.Text;
            FrameworkElement icon = row.Button != PadButton.None ? new PadGlyph(row.Button, 38) : row.Icon == null ? null : Ui.Glyph(row.Icon, 26, row.Danger ? Theme.Danger : Theme.Dim);
            if (icon != null) { icon.HorizontalAlignment = HorizontalAlignment.Center; grid.Children.Add(icon); }

            var text = Ui.Stack(Orientation.Vertical, Ui.Text(row.Title, 25, colour));
            if (row.Detail != null)
            {
                var detail = Ui.Text(row.Detail, 19, Theme.Faint).At(0, 3);
                detail.TextWrapping = TextWrapping.Wrap;
                text.Children.Add(detail);
            }
            text.At(row.Icon == null && row.Button == PadButton.None ? -36 : 8, 15, 24, 16, HorizontalAlignment.Stretch, VerticalAlignment.Center);
            grid.Children.Add(text.Column(1));
            var side = new Grid { Margin = new Thickness(0, 0, 26, 0), VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(side.Column(2));

            var face = new Border { CornerRadius = new CornerRadius(12), Background = Theme.Clear, Child = grid, MinHeight = 74 };
            var ring = new FocusRing(12, -3, 3, 3);
            var holder = new Grid { Margin = new Thickness(4, 3, 4, 3) };
            holder.Children.Add(face);
            holder.Children.Add(ring);
            var index = _rows.Count;
            holder.MouseLeftButtonUp += (_, _) => { Select(index); Press(); };
            _panel.Children.Add(holder);
            _rows.Add((row, face, ring, side));
            DrawSide(index, false);
        }

        void DrawSide(int i, bool selected)
        {
            var (row, _, _, side) = _rows[i];
            if (side == null) return;
            side.Children.Clear();
            if (row.On != null)
            {
                var on = row.On();
                var knob = new Ellipse { Width = 24, Height = 24, Fill = on ? Theme.Ink : Theme.Text, Margin = new Thickness(5), HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left };
                side.Children.Add(new Border { Width = 62, Height = 34, CornerRadius = new CornerRadius(17), Background = on ? Theme.Accent : Theme.Line, Child = knob });
                return;
            }
            var s = Ui.Stack(Orientation.Horizontal);
            if (row.Level != null)
            {
                const double Width = 180;
                var bar = new Grid { Width = Width, Height = 8, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Theme.Line });
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Theme.Accent, Width = Math.Max(8, Width * MathX.Clamp(row.Level(), 0, 1)), HorizontalAlignment = HorizontalAlignment.Left });
                s.Children.Add(bar);
            }
            if (row.Swatch != null) s.Children.Add(new Ellipse { Width = 26, Height = 26, Fill = new SolidColorBrush(row.Swatch()), Margin = new Thickness(0, 0, 14, 0) });
            var choice = row.Adjust != null && row.Level == null;
            if (choice) s.Children.Add(Ui.Glyph(Icon.Left, 16, selected ? Theme.Text : Theme.Clear).At(0, 0, 12, 0, v: VerticalAlignment.Center));
            if (row.Value != null)
            {
                var value = Ui.Text(row.Value(), 23, selected ? Theme.Text : Theme.Dim);
                if (row.Level != null) { value.MinWidth = 52; value.TextAlignment = TextAlignment.Right; }
                value.MaxWidth = 420;
                s.Children.Add(value);
            }
            if (choice) s.Children.Add(Ui.Glyph(Icon.Right, 16, selected ? Theme.Text : Theme.Clear).At(12, 0, 0, 0, v: VerticalAlignment.Center));
            side.Children.Add(s);
        }

        /// <summary>Redraws every value after something changed.</summary>
        public void Refresh() { for (int i = 0; i < _rows.Count; i++) DrawSide(i, i == Index && _focused); }

        static readonly Brush Lit = Theme.Solid(0xFFFFFF, 0.13), Kept = Theme.Solid(0xFFFFFF, 0.07);

        void Mark(bool on)
        {
            if (Index < 0) return;
            var (_, face, ring, _) = _rows[Index];
            var lit = on && _focused;
            face.Background = lit ? Lit : on && KeepMark ? Kept : Theme.Clear;
            ring.Set(lit, 110);
            DrawSide(Index, lit);
        }

        public void Focus(bool on) { _focused = on; Mark(on || KeepMark); }

        void Select(int index)
        {
            if (index == Index) return;
            Mark(false);
            Index = index;
            Mark(true);
            Reveal(150);
            SelectionChanged?.Invoke();
        }

        bool Move(int step)
        {
            var next = Index + step;
            while (next >= 0 && next < _rows.Count && _rows[next].Row.Heading) next += step;
            if (next < 0 || next >= _rows.Count) return false;
            Select(next);
            return true;
        }

        void Reveal(int ms)
        {
            if (Index < 0 || ActualHeight < 1) return;
            // Bring a section's heading into view along with its first row.
            var first = Index > 0 && _rows[Index - 1].Row.Heading ? Index - 1 : Index;
            var top = ((FrameworkElement)_panel.Children[first]).TranslatePoint(new Point(), _panel).Y - 10;
            var e = (FrameworkElement)_panel.Children[Index];
            var bottom = e.TranslatePoint(new Point(), _panel).Y + e.ActualHeight + 12;
            var target = _offset;
            if (bottom - ActualHeight > target) target = bottom - ActualHeight;
            if (top < target) target = top;
            ScrollTo(target, ms);
        }

        void ScrollTo(double offset, int ms)
        {
            _offset = MathX.Clamp(offset, 0, Math.Max(0, _panel.ActualHeight - ActualHeight));
            _scroll.Glide(TranslateTransform.YProperty, -_offset, ms * 2);
        }

        void Press()
        {
            var row = Selected;
            if (row == null) return;
            Sfx.Select();
            if (row.Invoke != null) row.Invoke(); else row.Adjust?.Invoke(1);
            Refresh();
        }

        public bool OnPad(PadButton b, bool repeat)
        {
            switch (b)
            {
                case PadButton.Up: case PadButton.Down:
                    if (!Move(b == PadButton.Up ? -1 : 1)) return false;
                    Sfx.Move();
                    return true;
                case PadButton.Left: case PadButton.Right:
                    if (Selected?.Adjust == null) return false;
                    Selected.Adjust(b == PadButton.Left ? -1 : 1);
                    Sfx.Move();
                    Refresh();
                    return true;
                case PadButton.A:
                    if (!repeat) Press();
                    return true;
            }
            return false;
        }
    }

    /// <summary>A button: smoked glass at rest, solid white under the focus. Round when it is only a symbol.</summary>
    internal sealed class Pill : Grid
    {
        static readonly Color RestFace = ((SolidColorBrush)Theme.Glass).Color;
        readonly SolidColorBrush _face = new(RestFace), _ink = new(Colors.White);
        readonly FocusRing _ring;
        readonly ScaleTransform _scale = new(1, 1);
        bool _on;
        public Action Invoke;

        /// <param name="primary">The main action: wider, so it is the first thing the eye lands on.</param>
        public Pill(string icon, string label, bool primary = false, double height = 66)
        {
            Height = height;
            var content = Ui.Stack(Orientation.Horizontal);
            content.HorizontalAlignment = HorizontalAlignment.Center;
            if (icon != null) content.Children.Add(Ui.Glyph(icon, height * (label == null ? 0.4 : 0.32), _ink).At(0, 0, label == null ? 0 : height * 0.2, 0, v: VerticalAlignment.Center));
            if (label != null) content.Children.Add(Ui.Text(label, height * 0.38, _ink, true).At(0, 0, 0, height * 0.03, v: VerticalAlignment.Center));
            var radius = label == null ? height / 2 : height * 0.24;
            var side = label == null ? 0 : height * 0.46;
            Children.Add(new Border
            {
                CornerRadius = new CornerRadius(radius), Background = _face, Padding = new Thickness(side, 0, side, 0),
                MinWidth = label == null ? height : height * (primary ? 4.55 : 2.2), Child = content,
            });
            Children.Add(_ring = new FocusRing(radius, 4, 3, 7));
            VerticalAlignment = VerticalAlignment.Center;
            RenderTransform = _scale;
            RenderTransformOrigin = new Point(0.5, 0.5);
            MouseLeftButtonUp += (_, _) => Invoke?.Invoke();
            MouseEnter += (_, _) => { if (!_on) _face.Colour(Theme.Alpha(Theme.Rgb(0x7A818E), 0.8), 120); };
            MouseLeave += (_, _) => { if (!_on) _face.Colour(RestFace, 160); };
        }

        public void Select(bool on)
        {
            if (on == _on) return;
            _on = on;
            _ring.Set(on);
            _face.Colour(on ? Colors.White : RestFace, 130);
            _ink.Colour(on ? Theme.Rgb(0x0A0C11) : Colors.White, 130);
            var k = !on ? 1 : ActualWidth > Height * 2 ? 1.02 : 1.07;
            _scale.Glide(ScaleTransform.ScaleXProperty, k, 320);
            _scale.Glide(ScaleTransform.ScaleYProperty, k, 320);
        }

        /// <summary>A short dip, as if the button gave way under the thumb.</summary>
        public void Dip()
        {
            if (Theme.ReduceMotion) return;
            var back = _on ? ActualWidth > Height * 2 ? 1.02 : 1.07 : 1;
            _scale.Jump(ScaleTransform.ScaleXProperty, back * 0.95); _scale.Jump(ScaleTransform.ScaleYProperty, back * 0.95);
            _scale.Glide(ScaleTransform.ScaleXProperty, back, 360); _scale.Glide(ScaleTransform.ScaleYProperty, back, 360);
        }
    }

    /// <summary>Left and right movement along a line of pills.</summary>
    internal sealed class PillRow : StackPanel
    {
        readonly List<Pill> _pills = new();
        bool _focused;
        public int Index { get; private set; }
        public int Count => _pills.Count;

        public PillRow() => Orientation = Orientation.Horizontal;

        public void Set(int index, params Pill[] pills)
        {
            Children.Clear();
            _pills.Clear();
            foreach (var p in pills.Where(p => p != null))
            {
                p.Margin = new Thickness(0, 0, 18, 0);
                _pills.Add(p);
                Children.Add(p);
            }
            Index = MathX.Clamp(index, 0, Math.Max(0, _pills.Count - 1));
            Focus(_focused);
        }

        public void Focus(bool on) { _focused = on; for (int i = 0; i < _pills.Count; i++) _pills[i].Select(on && i == Index); }

        public bool Move(int step)
        {
            var next = Index + step;
            if (next < 0 || next >= _pills.Count) return false;
            Index = next;
            Focus(_focused);
            return true;
        }

        public void Press() { if (Index >= _pills.Count) return; _pills[Index].Dip(); _pills[Index].Invoke?.Invoke(); }
    }
}
