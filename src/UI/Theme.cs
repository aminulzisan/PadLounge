using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PadLounge.UI
{
    /// <summary>Colours, type and motion. Sizes are for a stage 1080 units tall, which is then scaled to the real screen.</summary>
    internal static class Theme
    {
        public static readonly Color InkColor = Rgb(0x05070B);
        public static readonly Brush Ink = Solid(0x05070B);
        public static readonly Brush Panel = Solid(0x14171D);
        public static readonly Brush Raised = Solid(0x262A33);
        public static readonly Brush Line = Solid(0xFFFFFF, 0.13);
        public static readonly Brush Text = Solid(0xFFFFFF);
        public static readonly Brush Dim = Solid(0xBFC4CE);
        public static readonly Brush Faint = Solid(0x8D94A1);
        public static readonly Brush Danger = Solid(0xFF7B72);
        public static readonly Brush Good = Solid(0x6BD98F);
        public static readonly Brush Clear = Brushes.Transparent;

        /// <summary>Buttons at rest: smoked glass that keeps white text readable on bright artwork.</summary>
        public static readonly Brush Glass = Solid(0x5B616C, 0.74);
        /// <summary>Information cards and other panels that sit on the artwork.</summary>
        public static readonly Brush Card = Solid(0x0D1222, 0.80);
        public static readonly Brush Slate = Solid(0x1D212A);
        /// <summary>Menus and dialogs that lie over a page.</summary>
        public static readonly Brush Sheet = Solid(0x181C25, 0.985);

        /// <summary>Only for progress, switches and small symbols; focus is always white. Not frozen, so a change recolours everything at once.</summary>
        public static readonly SolidColorBrush Accent = new(Rgb(0x78B0FF));

        public const string DefaultAccent = "Blue";
        public static readonly Dictionary<string, int> Accents = new()
        {
            ["Blue"] = 0x78B0FF, ["White"] = 0xF2F4F8, ["Mint"] = 0x62DDB2, ["Violet"] = 0xB4A2FF, ["Rose"] = 0xFF8FB8, ["Amber"] = 0xFFB454,
        };

        public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Body = new("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

        public static bool ReduceMotion;

        public static void SetAccent(string name) => Accent.Color = Rgb(Accents.TryGetValue(name ?? "", out var c) ? c : Accents[DefaultAccent]);

        public static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        public static Color Alpha(Color c, double a) => Color.FromArgb((byte)(a * 255), c.R, c.G, c.B);
        public static Brush Solid(int rgb, double alpha = 1) { var b = new SolidColorBrush(Alpha(Rgb(rgb), alpha)); b.Freeze(); return b; }
    }

    /// <summary>Code points in Segoe Fluent Icons that also exist in Segoe MDL2 Assets, for Windows 10.</summary>
    internal static class Icon
    {
        public const string Search = "\uE721", Settings = "\uE713", Power = "\uE7E8", Home = "\uE80F", Keyboard = "\uE765", Volume = "\uE767",
            Mute = "\uE74F", Brightness = "\uE706", Play = "\uE768", Next = "\uE893", Previous = "\uE892", Game = "\uE7FC", Mouse = "\uE962",
            Camera = "\uE722", Wifi = "\uE701", Bluetooth = "\uE702", Desktop = "\uE7F4", Windows = "\uE7C4", Close = "\uE711", More = "\uE712",
            Pin = "\uE718", Unpin = "\uE77A", Hide = "\uED1A", Show = "\uE890", Folder = "\uE8B7", Refresh = "\uE72C", Add = "\uE710",
            Info = "\uE946", Lock = "\uE72E", Moon = "\uE708", Restart = "\uE777", SignOut = "\uF3B1", Check = "\uE73E", Right = "\uE76C",
            Left = "\uE76B", Library = "\uE8F1", Apps = "\uE71D", Backspace = "\uE750", Shift = "\uE752", Enter = "\uE751", Help = "\uE897",
            Colour = "\uE790", Warning = "\uE7BA", Shield = "\uE7EF", Delete = "\uE74D", Clock = "\uE823", Sound = "\uE995", Motion = "\uE916", Text = "\uE8D2",
            Download = "\uE896", Star = "\uE735", Person = "\uE77B", Bulb = "\uE82F", Stopwatch = "\uE916", Ethernet = "\uE839", Tag = "\uE8EC", PlaySolid = "\uF5B0", ChevronUp = "\uE70E";
    }

    internal static class Ui
    {
        public static TextBlock Text(string text, double size, Brush brush = null, bool bold = false, bool display = false) => new()
        {
            Text = text, FontSize = size, Foreground = brush ?? Theme.Text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontFamily = display ? Theme.Display : Theme.Body, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };

        public static TextBlock Glyph(string icon, double size, Brush brush = null) => new()
        {
            Text = icon, FontFamily = Theme.Icons, FontSize = size, Foreground = brush ?? Theme.Text,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        };

        public static T At<T>(this T e, double left = 0, double top = 0, double right = 0, double bottom = 0,
            HorizontalAlignment h = HorizontalAlignment.Left, VerticalAlignment v = VerticalAlignment.Top) where T : FrameworkElement
        {
            e.Margin = new Thickness(left, top, right, bottom);
            e.HorizontalAlignment = h;
            e.VerticalAlignment = v;
            return e;
        }

        public static T Column<T>(this T e, int column) where T : UIElement { Grid.SetColumn(e, column); return e; }
        public static T RowIndex<T>(this T e, int row) where T : UIElement { Grid.SetRow(e, row); return e; }

        public static StackPanel Stack(Orientation direction, params UIElement[] children)
        {
            var s = new StackPanel { Orientation = direction };
            foreach (var c in children) if (c != null) s.Children.Add(c);
            return s;
        }

        public static Grid Columns(params GridLength[] widths)
        {
            var g = new Grid();
            foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            return g;
        }

        public static readonly GridLength Star = new(1, GridUnitType.Star);
    }

    /// <summary>Lays its content out on a stage 1080 units tall and scales that to fill any screen, from a handheld to a 4K TV.</summary>
    internal sealed class Stage : Decorator
    {
        const double DesignHeight = 1080, MinWidth1080 = 1500;
        readonly ScaleTransform _scale = new();
        public double StageWidth { get; private set; } = 1920;
        public double StageHeight { get; private set; } = DesignHeight;
        public double Scale => _scale.ScaleX;

        public Stage(FrameworkElement content) { content.LayoutTransform = _scale; Child = content; }

        protected override Size MeasureOverride(Size available)
        {
            if (double.IsInfinity(available.Width) || double.IsInfinity(available.Height) || available.Height < 1) return base.MeasureOverride(available);
            // Narrow screens scale by width instead, so nothing is cut off at the side.
            var k = Math.Min(available.Height / DesignHeight, available.Width / MinWidth1080);
            if (Math.Abs(_scale.ScaleX - k) > 1e-6) { _scale.ScaleX = k; _scale.ScaleY = k; }
            StageWidth = available.Width / k;
            StageHeight = available.Height / k;
            Child.Measure(available);
            return available;
        }

        protected override Size ArrangeOverride(Size size) { Child.Arrange(new Rect(size)); return size; }
    }
}
