using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PadLounge.Input;

namespace PadLounge.UI
{
    /// <summary>The page names at the top left, between the two shoulder buttons that switch them.</summary>
    internal sealed class TabLine : StackPanel
    {
        public const double Top_ = 61, Left_ = 69;
        static readonly Color On = Colors.White, Off = Theme.Alpha(Colors.White, 0.58);
        readonly SolidColorBrush[] _ink;

        public TabLine(string[] names, Action<int> pick)
        {
            Orientation = Orientation.Horizontal;
            Height = 60;
            this.At(Left_, Top_);
            _ink = new SolidColorBrush[names.Length];
            Children.Add(Shoulder(PadButton.L1, 0, 28));
            for (int i = 0; i < names.Length; i++)
            {
                var index = i;
                _ink[i] = new SolidColorBrush(Off);
                var tab = Ui.Text(names[i], 33, _ink[i], true, true).At(0, 0, 36, 4, v: VerticalAlignment.Center);
                tab.MouseLeftButtonUp += (_, _) => pick(index);
                Children.Add(tab);
            }
            Children.Add(Shoulder(PadButton.R1, -8, 0));
        }

        static FrameworkElement Shoulder(PadButton b, double left, double right) => new PadGlyph(b, 26, true).At(left, 0, right, 0, v: VerticalAlignment.Center);

        public void Mark(int index, int ms) { for (int i = 0; i < _ink.Length; i++) _ink[i].Colour(i == index ? On : Off, ms); }
    }
}
