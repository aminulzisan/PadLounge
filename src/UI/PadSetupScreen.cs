using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PadLounge.Core;
using PadLounge.Input;

namespace PadLounge.UI
{
    /// <summary>Goes through the buttons of a gamepad one by one and remembers which is which.</summary>
    internal sealed class PadSetupScreen : Screen
    {
        readonly HidPad _pad;
        readonly PadSetup _setup = new();
        readonly PadPicture _picture = new() { HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock _ask = Ui.Text("", 40, null, true, true), _detail = Ui.Text("", 24, Theme.Dim), _count = Ui.Text("", 21, Theme.Faint);
        readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(10) };
        readonly Border _card;
        long _doneAt, _problemUntil;

        public PadSetupScreen(LoungeApp app, HidPad pad) : base(app)
        {
            _pad = pad;
            foreach (var t in new[] { _ask, _detail, _count }) t.HorizontalAlignment = HorizontalAlignment.Center;
            _card = new Border
            {
                Background = Theme.Sheet, CornerRadius = new CornerRadius(22), Padding = new Thickness(60, 44, 60, 44), Width = 960,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Stack(Orientation.Vertical, _count, _picture.At(0, 26, 0, 30, HorizontalAlignment.Center), _ask, _detail.At(0, 10, h: HorizontalAlignment.Center)),
            };
            Children.Add(_card);
            _timer.Tick += (_, _) => Tick();
        }

        public override string Focused => _setup.Finished ? "Finished" : _setup.Current.Ask;

        public override (PadButton, string)[] Hints => _setup.Finished ? new (PadButton, string)[0]
            : _setup.CanSkip ? new[] { (PadButton.A, "Skip"), (PadButton.B, "Previous, or hold to cancel") } : new[] { (PadButton.B, "Cancel") };

        public override void Shown()
        {
            _pad.Learning = true;
            _card.Zoom(0.94, 1, 1, 340);
            Draw();
            _timer.Start();
        }

        public override void Hidden()
        {
            _timer.Stop();
            _pad.Learning = false;
        }

        void Tick()
        {
            if (!_pad.Connected || !Shell.IsVisible || Shell.WindowState == WindowState.Minimized) { Shell.CloseModal(this); return; }
            if (_doneAt > 0) { if (Clock.Ms - _doneAt > 1100) Shell.CloseModal(this); return; }
            if (_problemUntil > 0 && Clock.Ms > _problemUntil) { _problemUntil = 0; Draw(); }
            foreach (var result in _setup.Update(_pad.TakeReadings(), Clock.Ms))
            {
                Handle(result);
                if (_doneAt > 0 || result == PadSetup.Result.Cancelled) return;
            }
        }

        void Handle(PadSetup.Result result)
        {
            switch (result)
            {
                case PadSetup.Result.Nothing: return;
                case PadSetup.Result.Cancelled: Shell.CloseModal(this); return;
                case PadSetup.Result.AlreadyUsed:
                    Sfx.Edge();
                    _problemUntil = Clock.Ms + 1800;
                    _detail.Text = "That one is already in use. Try another";
                    return;
                case PadSetup.Result.Learned: Sfx.Move(); break;
                default: Sfx.Back(); break;
            }
            _problemUntil = 0;
            if (_setup.Finished) Save();
            Draw();
            Shell.UpdateHints();
        }

        void Save()
        {
            _doneAt = Clock.Ms;
            App.Settings.SetPadMap(_pad.Key, _setup.Map);
            _pad.UseMap(_setup.Map);
            App.SettingsChanged();
            Shell.RefreshPages();
        }

        void Draw()
        {
            var step = _setup.Current;
            _count.Text = step == null ? _pad.Name : $"{_pad.Name}  ·  {_setup.Index + 1} of {PadSetup.Steps.Length}";
            _ask.Text = step?.Ask ?? "All set";
            _detail.Text = step?.Detail ?? "Every controller of this model now works this way";
            _picture.Show(step?.Target);
        }

        /// <summary>From the keyboard, the mouse or another controller. This one's own buttons arrive through its readings.</summary>
        public override bool OnPad(PadButton b, bool repeat)
        {
            if (_doneAt > 0) return true;
            if (b == PadButton.A && !repeat) Handle(_setup.Skip());
            else if (b == PadButton.B) Handle(repeat ? PadSetup.Result.Cancelled : _setup.Previous());
            return true;
        }
    }

    /// <summary>A plain gamepad drawing with one part lit.</summary>
    internal sealed class PadPicture : FrameworkElement
    {
        static readonly Geometry Body = Geometry.Parse(
            "M150,92 C205,82 435,82 490,92 C560,102 592,175 612,292 C622,352 590,388 548,374 C505,360 482,302 440,290 L200,290 C158,302 135,360 92,374 C50,388 18,352 28,292 C48,175 80,102 150,92 Z");
        static readonly Dictionary<string, Rect> Boxes = new()
        {
            ["L2"] = new Rect(124, 12, 88, 60), ["R2"] = new Rect(428, 12, 88, 60), ["L1"] = new Rect(104, 58, 128, 60), ["R1"] = new Rect(408, 58, 128, 60),
            ["Up"] = new Rect(149, 123, 24, 34), ["Down"] = new Rect(149, 177, 24, 34), ["Left"] = new Rect(117, 155, 34, 24), ["Right"] = new Rect(171, 155, 34, 24),
            ["View"] = new Rect(232, 118, 34, 15), ["Menu"] = new Rect(374, 118, 34, 15),
        };
        static readonly Dictionary<string, (Point Centre, double Radius)> Dots = new()
        {
            ["A"] = (new Point(479, 205), 18), ["B"] = (new Point(517, 167), 18), ["X"] = (new Point(441, 167), 18), ["Y"] = (new Point(479, 129), 18), ["Guide"] = (new Point(320, 178), 18),
        };
        static readonly Point LeftStick = new(240, 238), RightStick = new(400, 238);
        string _lit;

        public PadPicture() { Width = 640; Height = 384; }

        public void Show(string part) { _lit = part; InvalidateVisual(); }

        protected override void OnRender(DrawingContext d)
        {
            var edge = new Pen(Theme.Line, 2);
            Brush Fill(string part) => part == _lit ? Theme.Text : Theme.Solid(0x3A404C);
            // The shoulder buttons lie behind each other and behind the body, with a gap in the colour of the card in between.
            var gap = new Pen(Theme.Sheet, 8);
            foreach (var b in Boxes) if (b.Key.Length == 2 && b.Key != "Up") d.DrawRoundedRectangle(Fill(b.Key), gap, b.Value, 16, 16);
            d.DrawGeometry(null, new Pen(Theme.Sheet, 12), Body);
            d.DrawGeometry(Theme.Raised, edge, Body);
            foreach (var b in Boxes) if (b.Key.Length != 2 || b.Key == "Up") d.DrawRoundedRectangle(Fill(b.Key), null, b.Value, 6, 6);
            foreach (var c in Dots) d.DrawEllipse(Fill(c.Key), null, c.Value.Centre, c.Value.Radius, c.Value.Radius);
            Stick(d, LeftStick, "L");
            Stick(d, RightStick, "R");
        }

        void Stick(DrawingContext d, Point centre, string side)
        {
            var push = _lit == side + "X" ? new Vector(17, 0) : _lit == side + "Y" ? new Vector(0, -17) : default;
            var lit = _lit == side + "3" || push.Length > 0;
            d.DrawEllipse(Theme.Panel, new Pen(Theme.Line, 2), centre, 42, 42);
            d.DrawEllipse(lit ? Theme.Text : Theme.Solid(0x3A404C), null, centre + push, 27, 27);
            if (push.Length == 0) return;
            // An arrow outside the ring, in the direction to push.
            var tip = centre + push * (68.0 / 17);
            var back = push / push.Length * 16;
            var side1 = new Vector(-back.Y, back.X) * 0.75;
            var arrow = new StreamGeometry();
            using (var g = arrow.Open()) { g.BeginFigure(tip, true, true); g.LineTo(tip - back + side1, true, false); g.LineTo(tip - back - side1, true, false); }
            d.DrawGeometry(Theme.Text, null, arrow);
        }
    }
}
