using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PadLounge.Input;

namespace PadLounge.UI
{
    /// <summary>Which controller's symbols to draw.</summary>
    internal static class Glyphs
    {
        public static PadFamily Family { get; private set; }
        public static bool Swapped { get; private set; }
        public static event Action Changed;

        public static void Set(PadFamily family, bool swapped)
        {
            if (family == Family && swapped == Swapped) return;
            Family = family; Swapped = swapped;
            Changed?.Invoke();
        }

        /// <summary>The button's name in words, for the connected controller.</summary>
        public static string Name(PadButton b)
        {
            var ps = Family == PadFamily.PlayStation;
            return b switch
            {
                PadButton.A => ps ? "Cross" : "A",
                PadButton.B => ps ? "Circle" : "B",
                PadButton.X => ps ? "Square" : "X",
                PadButton.Y => ps ? "Triangle" : "Y",
                PadButton.L1 => ps ? "L1" : "LB",
                PadButton.R1 => ps ? "R1" : "RB",
                PadButton.L2 => ps ? "L2" : "LT",
                PadButton.R2 => ps ? "R2" : "RT",
                PadButton.L3 => ps ? "L3" : "Left stick press",
                PadButton.R3 => ps ? "R3" : "Right stick press",
                PadButton.View => ps ? "Create / Share" : "View",
                PadButton.Menu => ps ? "Options" : "Menu",
                PadButton.Guide => ps ? "PS button" : "Xbox button",
                PadButton.Touch => "Touchpad press",
                PadButton.LeftStick => "Left stick",
                PadButton.RightStick => "Right stick",
                PadButton.DPad => ps ? "Directional buttons" : "D-pad",
                PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right => (ps ? "Directional " : "D-pad ") + b.ToString().ToLowerInvariant(),
                _ => b.ToString(),
            };
        }
    }

    /// <summary>A controller button drawn as vectors: solid white with a black symbol, matching the controller in use.</summary>
    internal sealed class PadGlyph : FrameworkElement
    {
        static readonly Typeface Face = new(Theme.Display, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        readonly Brush _cap, _mark;
        readonly double _size;
        readonly PadButton _button;

        /// <param name="quiet">Dark with grey text, for badges that should stay in the background.</param>
        public PadGlyph(PadButton button, double size, bool quiet = false)
        {
            _button = button;
            _size = size;
            _cap = quiet ? Theme.Solid(0x3A3F49, 0.78) : Theme.Text;
            _mark = quiet ? Theme.Solid(0xC9CDD6) : Theme.Solid(0x0A0C11);
            Height = size;
            Width = WidthFor(button) * size;
            VerticalAlignment = VerticalAlignment.Center;
            Loaded += (_, _) => { Glyphs.Changed -= InvalidateVisual; Glyphs.Changed += InvalidateVisual; InvalidateVisual(); };
            Unloaded += (_, _) => Glyphs.Changed -= InvalidateVisual;
        }

        static double WidthFor(PadButton b) => b switch
        {
            PadButton.L1 or PadButton.R1 or PadButton.L2 or PadButton.R2 => 1.3,
            PadButton.Touch => 1.4,
            _ => 1,
        };

        Pen Line(double width) => new(_mark, _size * width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

        protected override void OnRender(DrawingContext dc)
        {
            double s = _size, w = Width;
            var ps = Glyphs.Family == PadFamily.PlayStation;
            var center = new Point(w / 2, s / 2);
            var b = _button;
            // Hints always name the button that really confirms, even when confirm and back are swapped.
            if (Glyphs.Swapped) b = b == PadButton.A ? PadButton.B : b == PadButton.B ? PadButton.A : b;

            switch (b)
            {
                case PadButton.A: case PadButton.B: case PadButton.X: case PadButton.Y:
                    dc.DrawEllipse(_cap, null, center, s * 0.48, s * 0.48);
                    if (ps) Shape(dc, b, s);
                    else Letter(dc, b.ToString(), center, s * 0.62);
                    break;
                case PadButton.L1: case PadButton.R1:
                    dc.DrawRoundedRectangle(_cap, null, new Rect(0, s * 0.1, w, s * 0.8), s * 0.22, s * 0.22);
                    Letter(dc, Glyphs.Name(b), center, s * 0.56);
                    break;
                case PadButton.L2: case PadButton.R2:
                    var shape = Geometry.Parse(FormattableString.Invariant(
                        $"M 0,{s * .5} A {w / 2},{s * .4} 0 0 1 {w},{s * .5} L {w},{s * .76} A {s * .14},{s * .14} 0 0 1 {w - s * .14},{s * .9} L {s * .14},{s * .9} A {s * .14},{s * .14} 0 0 1 0,{s * .76} Z"));
                    dc.DrawGeometry(_cap, null, shape);
                    Letter(dc, Glyphs.Name(b), new Point(center.X, s * 0.54), s * 0.54);
                    break;
                case PadButton.L3: case PadButton.R3:
                    dc.DrawEllipse(null, new Pen(_cap, s * 0.07), center, s * 0.445, s * 0.445);
                    dc.DrawEllipse(_cap, null, center, s * 0.33, s * 0.33);
                    Letter(dc, b == PadButton.L3 ? "L" : "R", center, s * 0.46);
                    break;
                case PadButton.LeftStick: case PadButton.RightStick:
                    // Four arrows around the cap tell "move" apart from "press".
                    foreach (var (ax, ay) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0) })
                    {
                        var tip = new Point(center.X + ax * s * 0.49, center.Y + ay * s * 0.49);
                        var arrow = new StreamGeometry();
                        using (var g = arrow.Open())
                        {
                            g.BeginFigure(tip, true, true);
                            g.LineTo(new Point(tip.X - ax * s * 0.11 + ay * s * 0.1, tip.Y - ay * s * 0.11 + ax * s * 0.1), false, false);
                            g.LineTo(new Point(tip.X - ax * s * 0.11 - ay * s * 0.1, tip.Y - ay * s * 0.11 - ax * s * 0.1), false, false);
                        }
                        dc.DrawGeometry(_cap, null, arrow);
                    }
                    dc.DrawEllipse(_cap, null, center, s * 0.32, s * 0.32);
                    Letter(dc, b == PadButton.LeftStick ? "L" : "R", center, s * 0.44);
                    break;
                case PadButton.DPad: case PadButton.Up: case PadButton.Down: case PadButton.Left: case PadButton.Right:
                    double arm = s * 0.3, reach = s * 0.45;
                    dc.DrawRoundedRectangle(_cap, null, new Rect(center.X - arm / 2, center.Y - reach, arm, reach * 2), s * 0.06, s * 0.06);
                    dc.DrawRoundedRectangle(_cap, null, new Rect(center.X - reach, center.Y - arm / 2, reach * 2, arm), s * 0.06, s * 0.06);
                    if (b == PadButton.DPad) break;
                    var (dx, dy) = b switch { PadButton.Up => (0, -1), PadButton.Down => (0, 1), PadButton.Left => (-1, 0), _ => (1, 0) };
                    dc.DrawEllipse(_mark, null, new Point(center.X + dx * s * 0.29, center.Y + dy * s * 0.29), s * 0.09, s * 0.09);
                    break;
                case PadButton.View when !ps:
                    dc.DrawEllipse(_cap, null, center, s * 0.48, s * 0.48);
                    dc.DrawRectangle(null, Line(0.06), new Rect(s * 0.28, s * 0.3, s * 0.27, s * 0.24));
                    dc.DrawRectangle(_cap, Line(0.06), new Rect(s * 0.43, s * 0.44, s * 0.29, s * 0.26));
                    break;
                case PadButton.View:
                    dc.DrawRoundedRectangle(_cap, null, new Rect(s * 0.31, s * 0.08, s * 0.38, s * 0.84), s * 0.19, s * 0.19);
                    foreach (var angle in new[] { -0.5, 0, 0.5 })
                        dc.DrawLine(Line(0.055), new Point(s * 0.5 + angle * s * 0.12, s * 0.58), new Point(s * 0.5 + angle * s * 0.34, s * 0.38));
                    break;
                case PadButton.Menu:
                    if (ps) dc.DrawRoundedRectangle(_cap, null, new Rect(s * 0.29, s * 0.08, s * 0.42, s * 0.84), s * 0.21, s * 0.21);
                    else dc.DrawEllipse(_cap, null, center, s * 0.48, s * 0.48);
                    var half = ps ? 0.1 : 0.17;
                    foreach (var y in new[] { 0.37, 0.5, 0.63 }) dc.DrawLine(Line(0.065), new Point(s * (0.5 - half), s * y), new Point(s * (0.5 + half), s * y));
                    break;
                case PadButton.Guide:
                    dc.DrawEllipse(_cap, null, center, s * 0.48, s * 0.48);
                    if (ps) Letter(dc, "PS", center, s * 0.48);
                    else
                    {
                        // A house, because an X would be taken for the X button.
                        var home = Geometry.Parse(FormattableString.Invariant(
                            $"M {s * .5},{s * .235} L {s * .765},{s * .47} H {s * .69} V {s * .72} H {s * .565} V {s * .56} H {s * .435} V {s * .72} H {s * .31} V {s * .47} H {s * .235} Z"));
                        dc.DrawGeometry(_mark, new Pen(_mark, s * 0.03) { LineJoin = PenLineJoin.Round }, home);
                    }
                    break;
                case PadButton.Touch:
                    dc.DrawRoundedRectangle(_cap, null, new Rect(0, s * 0.12, w, s * 0.76), s * 0.16, s * 0.16);
                    dc.DrawEllipse(_mark, null, center, s * 0.1, s * 0.1);
                    break;
            }
        }

        void Shape(DrawingContext dc, PadButton b, double s)
        {
            double c = s / 2, r = s * 0.22;
            var pen = Line(0.085);
            switch (b)
            {
                case PadButton.A:
                    dc.DrawLine(pen, new Point(c - r * 0.85, c - r * 0.85), new Point(c + r * 0.85, c + r * 0.85));
                    dc.DrawLine(pen, new Point(c + r * 0.85, c - r * 0.85), new Point(c - r * 0.85, c + r * 0.85));
                    break;
                case PadButton.B: dc.DrawEllipse(null, pen, new Point(c, c), r, r); break;
                case PadButton.X: dc.DrawRectangle(null, pen, new Rect(c - r * 0.85, c - r * 0.85, r * 1.7, r * 1.7)); break;
                case PadButton.Y:
                    var g = new StreamGeometry();
                    using (var x = g.Open())
                    {
                        x.BeginFigure(new Point(c, c - r * 1.15), false, true);
                        x.LineTo(new Point(c + r * 1.08, c + r * 0.72), true, true);
                        x.LineTo(new Point(c - r * 1.08, c + r * 0.72), true, true);
                    }
                    dc.DrawGeometry(null, pen, g);
                    break;
            }
        }

        void Letter(DrawingContext dc, string text, Point center, double size)
        {
            var f = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, _mark, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(f, new Point(center.X - f.WidthIncludingTrailingWhitespace / 2, center.Y - f.Height / 2));
        }
    }

    /// <summary>The line along the bottom that says what each button does. Each hint also works with a mouse click.</summary>
    internal sealed class HintBar : StackPanel
    {
        readonly Action<PadButton> _click;
        readonly double _size;

        public HintBar(Action<PadButton> click, double size = 32)
        {
            _click = click;
            _size = size;
            Orientation = Orientation.Horizontal;
        }

        public void Set(params (PadButton Button, string Label)[] hints)
        {
            Children.Clear();
            for (int i = 0; i < hints.Length; i++)
            {
                var (button, label) = hints[i];
                var hint = Ui.Stack(Orientation.Horizontal, new PadGlyph(button, _size));
                if (label.Length > 0)
                {
                    var text = Ui.Text(label.ToUpper(CultureInfo.CurrentCulture), _size * 0.66, Theme.Text, true).At(_size * 0.36, 0, 0, _size * 0.04, v: VerticalAlignment.Center);
                    hint.Children.Add(text);
                }
                // Without a label, the next button shares this one's.
                hint.Margin = new Thickness(0, 0, i == hints.Length - 1 ? 0 : _size * (label.Length == 0 ? 0.15 : 0.85), 0);
                hint.Background = Theme.Clear;
                hint.MouseLeftButtonUp += (_, _) => _click(button);
                Children.Add(hint);
            }
        }
    }
}
