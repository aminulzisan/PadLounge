using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PadLounge.UI
{
    /// <summary>
    /// The curve everything moves on: a spring that never overshoots. It leaves quickly, then settles for a long time,
    /// which is what makes console menus feel heavy and smooth instead of snappy.
    /// </summary>
    internal sealed class Settle : EasingFunctionBase
    {
        const double Pull = 9.5;
        static readonly double End = At(1);
        static double At(double t) => 1 - (1 + Pull * t) * Math.Exp(-Pull * t);
        protected override double EaseInCore(double t) => 1 - At(1 - t) / End;     // WPF flips this for ease-out
        protected override Freezable CreateInstanceCore() => new Settle();
    }

    internal static class Anim
    {
        public static readonly IEasingFunction Out = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
        public static readonly IEasingFunction Spring = Frozen(new Settle { EasingMode = EasingMode.EaseOut });
        public static readonly IEasingFunction InOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseInOut });

        static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }

        public static void To(this IAnimatable target, DependencyProperty property, double value, int ms = 180, Action done = null, IEasingFunction ease = null, int delay = 0)
        {
            if (Theme.ReduceMotion) ms = delay = 0;
            if (ms <= 0 && delay <= 0)
            {
                target.BeginAnimation(property, null);
                ((DependencyObject)target).SetValue(property, value);
                done?.Invoke();
                return;
            }
            var a = new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease ?? Out };
            if (delay > 0) a.BeginTime = TimeSpan.FromMilliseconds(delay);
            if (done != null) a.Completed += (_, _) => done();
            target.BeginAnimation(property, a, HandoffBehavior.SnapshotAndReplace);
        }

        /// <summary>Moves on the console curve. Durations are longer than for <see cref="To"/> because most of the travel happens early.</summary>
        public static void Glide(this IAnimatable target, DependencyProperty property, double value, int ms = 460, Action done = null, int delay = 0) =>
            target.To(property, value, ms, done, Spring, delay);

        public static void Jump(this IAnimatable target, DependencyProperty property, double value)
        {
            target.BeginAnimation(property, null);
            ((DependencyObject)target).SetValue(property, value);
        }

        public static void Colour(this SolidColorBrush brush, Color to, int ms)
        {
            if (Theme.ReduceMotion || ms <= 0) { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; return; }
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out });
        }

        public static void Fade(this UIElement e, double to, int ms = 180, Action done = null, int delay = 0) => e.To(UIElement.OpacityProperty, to, ms, done, null, delay);

        /// <summary>Slides an element in from a small offset while it fades in. With a delay, a group arrives one after another.</summary>
        public static void Enter(this FrameworkElement e, double dx, double dy, int ms = 420, int delay = 0)
        {
            if (Theme.ReduceMotion) { e.RenderTransform = Transform.Identity; e.Jump(UIElement.OpacityProperty, 1); return; }
            var move = new TranslateTransform(dx, dy);
            e.RenderTransform = move;
            e.Jump(UIElement.OpacityProperty, 0);
            e.Fade(1, ms * 2 / 3, null, delay);
            if (dx != 0) move.Glide(TranslateTransform.XProperty, 0, ms, null, delay);
            if (dy != 0) move.Glide(TranslateTransform.YProperty, 0, ms, null, delay);
        }

        /// <summary>A whole page or panel arriving from slightly nearer or further away.</summary>
        public static void Zoom(this FrameworkElement e, double from, double to, double opacity, int ms, Action done = null)
        {
            if (Theme.ReduceMotion) { e.RenderTransform = Transform.Identity; e.Fade(opacity, 0, done); return; }
            var scale = new ScaleTransform(from, from);
            e.RenderTransformOrigin = new Point(0.5, 0.5);
            e.RenderTransform = scale;
            scale.Glide(ScaleTransform.ScaleXProperty, to, ms);
            scale.Glide(ScaleTransform.ScaleYProperty, to, ms);
            e.Fade(opacity, ms * 2 / 3, done);
        }
    }

    /// <summary>
    /// The outline that shows where you are: a fine white line with a soft halo, and a glint of light that travels across it
    /// when it arrives and now and then while it stays. Nothing runs between glints, or while another program is in use, so PadLounge costs a game nothing.
    /// </summary>
    internal sealed class FocusRing : FrameworkElement
    {
        readonly double _radius, _thickness, _halo;
        readonly LinearGradientBrush _light;
        readonly TranslateTransform _travel = new(-1.3, 0);
        DispatcherTimer _again;
        bool _on;

        /// <param name="radius">Corner radius of the element it surrounds.</param>
        /// <param name="gap">Space between that element and the line; 0 or less draws the line on its edge.</param>
        public FocusRing(double radius, double gap = 4, double thickness = 3, double halo = 9)
        {
            _thickness = thickness;
            _halo = halo;
            _radius = Math.Max(1, radius + gap + thickness / 2);
            Margin = new Thickness(-gap - thickness);
            Opacity = 0;
            IsHitTestVisible = false;
            var rest = Theme.Alpha(Colors.White, 0.80);
            _light = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.7), RelativeTransform = _travel };
            _light.GradientStops.Add(new GradientStop(rest, 0));
            _light.GradientStops.Add(new GradientStop(rest, 0.22));
            _light.GradientStops.Add(new GradientStop(Colors.White, 0.42));
            _light.GradientStops.Add(new GradientStop(Colors.White, 0.58));
            _light.GradientStops.Add(new GradientStop(rest, 0.78));
            _light.GradientStops.Add(new GradientStop(rest, 1));
            Unloaded += (_, _) => _again?.Stop();
        }

        public void Set(bool on, int ms = 140)
        {
            this.Fade(on ? 1 : 0, ms);
            if (on == _on) return;
            _on = on;
            if (!on) { _again?.Stop(); return; }
            if (Theme.ReduceMotion) return;
            Glint(80);
            _again ??= NewTimer();
            _again.Start();
        }

        DispatcherTimer NewTimer()
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4.5) };
            timer.Tick += (_, _) => { if (IsVisible && _on && Window.GetWindow(this)?.IsActive == true) Glint(0); };
            return timer;
        }

        void Glint(int delay)
        {
            _travel.Jump(TranslateTransform.XProperty, -1.3);
            _travel.To(TranslateTransform.XProperty, 1.3, 1300, null, Anim.InOut, delay);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double t = _thickness;
            var r = new Rect(t / 2, t / 2, Math.Max(0, ActualWidth - t), Math.Max(0, ActualHeight - t));
            for (var i = 1; i <= _halo; i++)
            {
                var k = 1 - i / (_halo + 1);
                var soft = new Pen(Theme.Solid(0xDDE8FF, 0.15 * k * k), 2);
                soft.Freeze();
                var out_ = r;
                out_.Inflate(t / 2 + i, t / 2 + i);
                dc.DrawRoundedRectangle(null, soft, out_, _radius + i, _radius + i);
            }
            dc.DrawRoundedRectangle(null, new Pen(_light, t), r, _radius, _radius);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); InvalidateVisual(); }
    }
}
