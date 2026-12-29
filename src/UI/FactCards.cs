using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PadLounge.Core;
using PadLounge.Library;

namespace PadLounge.UI
{
    /// <summary>The information cards under a game. Each one is there only if this PC really has the facts for it.</summary>
    internal static class FactCards
    {
        static readonly Brush Heading = Theme.Solid(0xB4C3E4), Track = Theme.Solid(0xFFFFFF, 0.2), Chip = Theme.Solid(0xFFFFFF, 0.12);

        /// <param name="grow">When the achievements bar starts to fill, in milliseconds; negative draws it filled.</param>
        public static IEnumerable<FrameworkElement> For(LibraryItem item, int grow)
        {
            if (item.Kind != ItemKind.Game) yield break;
            var f = item.Facts;
            var time = Library.Describe.PlayTime(item.PlaySeconds);
            var size = Library.Describe.Size(item.SizeBytes);

            if (time.Length > 0)
            {
                var when = item.LastPlayed > 0 ? "Last played " + Lower(Library.Describe.LastPlayed(item.LastPlayed, DateTime.Now)) : "On this PC";
                var recent = f == null ? "" : Library.Describe.PlayTime(f.RecentSeconds);
                yield return Card(Icon.Stopwatch, "Your time", Amount(time), Small(recent.Length > 0 ? recent + " in the last 2 weeks" : when));
            }

            if (f?.ReviewPercent > 0)
            {
                var chips = Ui.Stack(Orientation.Horizontal);
                if (f.Metacritic > 0) chips.Children.Add(ChipOf(Icon.Star, f.Metacritic + " Metacritic"));
                if (size.Length > 0) chips.Children.Add(ChipOf(Icon.Download, size));
                yield return Card(Icon.Star, "Reviews", Amount(f.ReviewPercent + "%", "positive"), chips);
            }
            else if (size.Length > 0) yield return Card(Icon.Download, "Size", Amount(size), Small("Installed"));

            if (f?.AchievementsTotal > 0) yield return Achievements(f, grow);

            if (f?.Developer != null)
            {
                var facts = new List<string>();
                if (f.Released > 0) facts.Add(DateTimeOffset.FromUnixTimeSeconds(f.Released).ToString("MMM yyyy", CultureInfo.CurrentCulture));
                if (!string.IsNullOrEmpty(f.Genre)) facts.Add(f.Genre);
                var pad = f.Controller == "full" ? "Full controller support" : f.Controller == "partial" ? "Partial controller support" : null;
                var lines = new List<UIElement> { Ui.Text(f.Developer, 23, null, true) };
                if (facts.Count > 0) lines.Add(Small(string.Join("  ·  ", facts)));
                if (pad != null) lines.Add(Small(pad));
                yield return Card(Icon.Game, "About", lines.ToArray());
            }
        }

        static string Lower(string when) => when is "Today" or "Yesterday" ? when.ToLowerInvariant() : when;

        static FrameworkElement Achievements(ItemFacts f, int grow)
        {
            const double width = 330;
            var share = MathX.Clamp((double)f.AchievementsDone / f.AchievementsTotal, 0, 1);
            var percent = (int)Math.Floor(share * 100);
            var line = new Grid { Width = width };
            line.Children.Add(Amount(f.AchievementsDone.ToString(), "of " + f.AchievementsTotal));
            line.Children.Add(Ui.Text(percent + "%", 21, null, true).At(h: HorizontalAlignment.Right, v: VerticalAlignment.Bottom, bottom: 2));
            var fill = new Border { Height = 7, CornerRadius = new CornerRadius(3.5), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var bar = new Grid { Width = width, Margin = new Thickness(0, 7, 0, 7) };
            bar.Children.Add(new Border { Height = 7, CornerRadius = new CornerRadius(3.5), Background = Track });
            bar.Children.Add(fill);
            var target = share <= 0 ? 0 : Math.Max(7, width * share);
            if (grow < 0) fill.Width = target; else fill.Glide(FrameworkElement.WidthProperty, target, 1100, null, grow);
            var note = f.RarestAchievement != null ? $"Rarest: {f.RarestAchievement} ({f.RarestPercent.ToString("0.#")}%)" : f.LatestAchievement != null ? "Latest: " + f.LatestAchievement : null;
            var text = note == null ? null : Small(note);
            if (text != null) text.MaxWidth = width;
            return Card(null, "Achievements", line, bar, text);
        }

        static TextBlock Small(string text) => Ui.Text(text, 19, Theme.Dim).At(0, 3);

        /// <summary>A figure that stands out, with a quieter word after it.</summary>
        static FrameworkElement Amount(string big, string rest = null)
        {
            var parts = big.Split(' ');
            var s = Ui.Stack(Orientation.Horizontal, Ui.Text(parts[0], 38, null, true, true).At(v: VerticalAlignment.Bottom));
            var word = rest ?? string.Join(" ", parts.Skip(1));
            if (word.Length > 0) s.Children.Add(Ui.Text(word, 21, Theme.Text).At(9, 0, 0, 6, v: VerticalAlignment.Bottom));
            return s;
        }

        static FrameworkElement ChipOf(string icon, string text) => new Border
        {
            CornerRadius = new CornerRadius(8), Background = Chip, Padding = new Thickness(10, 4, 11, 5), Margin = new Thickness(0, 3, 8, 0),
            Child = Ui.Stack(Orientation.Horizontal, Ui.Glyph(icon, 14).At(0, 1, 7, 0, v: VerticalAlignment.Center), Ui.Text(text, 17, null, true)),
        };

        /// <summary>A trophy; the Windows icon font has none.</summary>
        static Path Cup() => new()
        {
            Data = Geometry.Parse("M5,1 H15 V3 H18.5 V5.5 C18.5,8.3 16.8,10 14.4,10.3 C13.6,11.6 12.5,12.4 11,12.8 V15.5 H14 V18 H6 V15.5 H9 V12.8 C7.5,12.4 6.4,11.6 5.6,10.3 C3.2,10 1.5,8.3 1.5,5.5 V3 H5 Z M5,4.8 H3.3 V5.5 C3.3,6.9 4,7.9 5.1,8.3 C5,7.7 5,7.2 5,6.5 Z M15,4.8 V6.5 C15,7.2 15,7.7 14.9,8.3 C16,7.9 16.7,6.9 16.7,5.5 V4.8 Z"),
            Fill = Theme.Accent, Width = 19, Height = 19, Stretch = Stretch.Uniform,
        };

        /// <param name="icon">Null draws the trophy.</param>
        static FrameworkElement Card(string icon, string heading, params UIElement[] lines)
        {
            var body = Ui.Stack(Orientation.Vertical, lines);
            body.Margin = new Thickness(0, 5, 0, 0);
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = Ui.Star });
            g.Children.Add(Ui.Stack(Orientation.Horizontal, (icon == null ? (FrameworkElement)Cup() : Ui.Glyph(icon, 18, Theme.Accent)).At(0, 1, 9, 0, v: VerticalAlignment.Center), Ui.Text(heading, 18, Heading, true)));
            g.Children.Add(body.RowIndex(1));
            return new Border { CornerRadius = new CornerRadius(12), Background = Theme.Card, Padding = new Thickness(20, 15, 22, 13), MinWidth = 238, Margin = new Thickness(0, 0, 17, 0), Child = g };
        }
    }
}
