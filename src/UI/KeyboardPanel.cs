using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PadLounge.Input;

namespace PadLounge.UI
{
    /// <summary>What a press on the keyboard asks for. The owner decides whether it goes to another app or to a search box.</summary>
    internal interface IKeySink
    {
        void Type(string text);
        void Backspace();
        /// <param name="done">True for the trigger, which also puts the keyboard away. The key on screen keeps it open.</param>
        void Enter(bool done);
        void MoveCaret(int step);
        void Command(ushort vk, ushort[] modifiers);
        void CloseKeyboard();
    }

    internal sealed class KeyboardPanel : Grid
    {
        const double Unit = 86, KeyHeight = 72, Gap = 8;
        public const double PanelWidth = Unit * KeyboardLayout.Units;
        public const double PanelHeight = (KeyHeight + Gap) * 5;

        enum ShiftState { Off, Once, Locked }

        sealed class KeyFace
        {
            public Border Element;
            public PadGlyph Badge;
            public readonly SolidColorBrush Fill = new(), Ink = new();
            public readonly ScaleTransform Scale = new(1, 1);
        }

        static readonly Color CharacterFill = Theme.Alpha(Colors.White, 0.115), OtherFill = Theme.Alpha(Colors.White, 0.055), Black = Theme.Rgb(0x0A0C11);

        readonly IKeySink _sink;
        readonly bool _shortcuts;
        readonly string _layout;
        readonly Canvas _canvas = new();
        readonly List<KeyFace[]> _faces = new();
        KeyDef[][] _rows;
        KeyPage _page;
        ShiftState _shift;
        int _row = 2, _column;
        double _x = 0.5;
        bool _focused = true;

        public KeyPage Page => _page;
        public string SelectedKey => Label(_rows[_row][_column]);

        public KeyboardPanel(IKeySink sink, string layout, bool shortcuts)
        {
            _sink = sink; _layout = layout; _shortcuts = shortcuts;
            Width = PanelWidth; Height = PanelHeight;
            Children.Add(_canvas);
            Show(KeyPage.Letters);
        }

        bool Raised => _shift != ShiftState.Off;

        string Label(KeyDef k) => k.Kind switch
        {
            KeyKind.Character => Raised ? k.Upper : k.Text,
            KeyKind.Shift => Icon.Shift, KeyKind.Backspace => Icon.Backspace, KeyKind.Enter => Icon.Enter,
            KeyKind.CaretLeft => Icon.Left, KeyKind.CaretRight => Icon.Right,
            _ => k.Text,
        };

        void Show(KeyPage page)
        {
            _page = page;
            _rows = KeyboardLayout.Rows(page, _layout, _shortcuts);
            _row = Math.Min(_row, _rows.Length - 1);
            _column = KeyboardLayout.ColumnAt(_rows[_row], _x);
            Draw();
        }

        void Draw()
        {
            _canvas.Children.Clear();
            _faces.Clear();
            for (int r = 0; r < _rows.Length; r++)
            {
                var faces = new KeyFace[_rows[r].Length];
                for (int c = 0; c < faces.Length; c++)
                {
                    var key = _rows[r][c];
                    var icon = key.Kind is KeyKind.Shift or KeyKind.Backspace or KeyKind.Enter or KeyKind.CaretLeft or KeyKind.CaretRight;
                    var label = Label(key);
                    var made = new KeyFace();
                    var text = icon ? Ui.Glyph(label, 24) : Ui.Text(label, key.Kind == KeyKind.Character ? 30 : 21);
                    text.HorizontalAlignment = HorizontalAlignment.Center;
                    text.Foreground = made.Ink;
                    var content = new Grid();
                    content.Children.Add(text);
                    var shortcut = ShortcutFor(key.Kind);
                    if (shortcut != PadButton.None) content.Children.Add(made.Badge = new PadGlyph(shortcut, 22, true).At(0, 7, 8, 0, HorizontalAlignment.Right));
                    if (shortcut != PadButton.None && key.Width <= 1) text.Margin = new Thickness(0, 16, 0, 0);      // no room beside the button badge
                    var face = new Border
                    {
                        Width = key.Width * Unit - Gap, Height = KeyHeight, CornerRadius = new CornerRadius(12), Child = content,
                        Background = made.Fill, RenderTransform = made.Scale, RenderTransformOrigin = new Point(0.5, 0.5),
                    };
                    Canvas.SetLeft(face, KeyboardLayout.Left(_rows[r], c) * Unit + Gap / 2);
                    Canvas.SetTop(face, r * (KeyHeight + Gap) + Gap / 2);
                    int row = r, column = c;
                    face.MouseLeftButtonDown += (_, e) => { e.Handled = true; Paint(_row, _column, false); _row = row; _column = column; _x = KeyboardLayout.Middle(_rows[row], column); Press(); };
                    made.Element = face;
                    faces[c] = made;
                    _canvas.Children.Add(face);
                }
                _faces.Add(faces);
                for (int c = 0; c < faces.Length; c++) Paint(r, c, false, 0);
            }
            Paint(_row, _column, _focused, 0);
        }

        static PadButton ShortcutFor(KeyKind kind) => kind switch
        {
            KeyKind.Backspace => PadButton.X, KeyKind.Space => PadButton.Y, KeyKind.Shift => PadButton.L2, KeyKind.Enter => PadButton.R2,
            KeyKind.CaretLeft => PadButton.L1, KeyKind.CaretRight => PadButton.R1, _ => PadButton.None,
        };

        /// <summary>The selected key turns white and lifts; the one you leave fades back, so the eye can follow the move.</summary>
        void Paint(int r, int c, bool selected, int ms = 90)
        {
            var key = _rows[r][c];
            var lit = key.Kind == KeyKind.Shift && Raised;
            var face = _faces[r][c];
            var once = lit && _shift == ShiftState.Once;
            face.Fill.Colour(selected ? Colors.White : lit ? Theme.Alpha(Theme.Accent.Color, once ? 0.55 : 1) : key.Kind is KeyKind.Character or KeyKind.Space ? CharacterFill : OtherFill, selected ? ms / 2 : ms * 2);
            face.Ink.Colour(selected || lit && !once ? Black : Colors.White, ms);
            if (face.Badge != null) face.Badge.Opacity = selected ? 0.85 : 1;
            face.Scale.Glide(ScaleTransform.ScaleXProperty, selected ? 1.07 : 1, ms * 3);
            face.Scale.Glide(ScaleTransform.ScaleYProperty, selected ? 1.1 : 1, ms * 3);
            Panel.SetZIndex(face.Element, selected ? 1 : 0);
        }

        public void Focus(bool on) { _focused = on; Paint(_row, _column, on); }

        void SetShift(ShiftState s) { if (_shift == s) return; _shift = s; Draw(); }

        void Press()
        {
            var key = _rows[_row][_column];
            Sfx.Move();
            switch (key.Kind)
            {
                case KeyKind.Character:
                    _sink.Type(Label(key));
                    if (_shift == ShiftState.Once) _shift = ShiftState.Off; else { Flash(); return; }
                    Draw();
                    Flash();
                    return;
                case KeyKind.Shift: SetShift(_shift switch { ShiftState.Off => ShiftState.Once, ShiftState.Once => ShiftState.Locked, _ => ShiftState.Off }); break;
                case KeyKind.Backspace: _sink.Backspace(); break;
                case KeyKind.Enter: _sink.Enter(false); break;
                case KeyKind.Space: _sink.Type(" "); break;
                case KeyKind.CaretLeft: _sink.MoveCaret(-1); break;
                case KeyKind.CaretRight: _sink.MoveCaret(1); break;
                case KeyKind.Page: Show(key.Target); return;
                case KeyKind.Command: _sink.Command(key.Vk, key.Modifiers); break;
                case KeyKind.Close: _sink.CloseKeyboard(); return;
            }
            Paint(_row, _column, _focused);
            Flash();
        }

        void Flash()
        {
            if (Theme.ReduceMotion) return;
            var s = _faces[_row][_column].Scale;
            s.Jump(ScaleTransform.ScaleXProperty, 0.94);
            s.Jump(ScaleTransform.ScaleYProperty, 0.94);
            s.Glide(ScaleTransform.ScaleXProperty, 1.07, 300);
            s.Glide(ScaleTransform.ScaleYProperty, 1.1, 300);
        }

        /// <summary>True when the selection is on the last key of its row, where a search page can move on to its results.</summary>
        public bool AtRightEdge => _column == _rows[_row].Length - 1;

        public bool OnPad(PadButton b, bool repeat)
        {
            int dx = b == PadButton.Left ? -1 : b == PadButton.Right ? 1 : 0, dy = b == PadButton.Up ? -1 : b == PadButton.Down ? 1 : 0;
            if (dx != 0 || dy != 0)
            {
                Paint(_row, _column, false);
                KeyboardLayout.Move(_rows, ref _row, ref _column, ref _x, dx, dy);
                Paint(_row, _column, true);
                Sfx.Move();
                return true;
            }
            switch (b)
            {
                case PadButton.A: if (!repeat || _rows[_row][_column].Kind is KeyKind.Backspace or KeyKind.CaretLeft or KeyKind.CaretRight) Press(); return true;
                case PadButton.X: _sink.Backspace(); Sfx.Move(); return true;
                case PadButton.Y: _sink.Type(" "); Sfx.Move(); return true;
                case PadButton.L1: _sink.MoveCaret(-1); return true;
                case PadButton.R1: _sink.MoveCaret(1); return true;
            }
            if (repeat) return false;
            switch (b)
            {
                case PadButton.L2: SetShift(Raised ? ShiftState.Off : ShiftState.Once); Sfx.Move(); return true;
                case PadButton.L3: SetShift(_shift == ShiftState.Locked ? ShiftState.Off : ShiftState.Locked); Sfx.Move(); return true;
                case PadButton.R2: _sink.Enter(true); Sfx.Select(); return true;
                case PadButton.View:
                    var last = _shortcuts ? KeyPage.Shortcuts : KeyPage.Accents;
                    Show(_page == last ? KeyPage.Letters : _page + 1);
                    Sfx.Select();
                    return true;
                case PadButton.B: case PadButton.Menu: _sink.CloseKeyboard(); return true;
            }
            return false;
        }
    }
}
