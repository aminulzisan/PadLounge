using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PadLounge.Control;
using PadLounge.Input;
using PadLounge.Library;

namespace PadLounge.UI
{
    /// <summary>Every open window as a live picture, to switch to or close.</summary>
    internal sealed class Switcher : ActiveOverlay
    {
        const double Side = 67, Top_ = 150, Bottom_ = 58 + 34, Gap = 34, Caption = 62, Radius = 14, Inset = 9;
        const int VisibleRows = 2;

        sealed class Card { public AppWindow Window; public Grid Element; public Border Screen; public FocusRing Ring; public IntPtr Thumbnail; }

        readonly Canvas _canvas = new();
        readonly TextBlock _empty = Ui.Text("No windows are open", 30, Theme.Dim), _count = Ui.Text("", 24, Theme.Dim);
        readonly HintBar _hints;
        readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(700) };
        readonly List<Card> _cards = new();
        List<AppWindow> _windows = new();
        int _index, _top, _columns = 2;
        IntPtr _askForce;
        double _width, _height;

        public Switcher(LoungeApp app) : base(app, false)
        {
            var plain = new LinearGradientBrush(Backdrop.At(0), Backdrop.At(1), 90);
            plain.Freeze();
            Background = plain;
            _hints = new HintBar(b => OnPad(b, false));
            Root.Children.Add(Ui.Text("Open windows", 33, null, true, true).At(Side + 2, 68));
            Root.Children.Add(_count.At(0, 76, Side, 0, HorizontalAlignment.Right));
            Root.Children.Add(_canvas);
            Root.Children.Add(_empty.At(h: HorizontalAlignment.Center, v: VerticalAlignment.Center));
            var strip = new Grid { Height = 58, Background = Theme.Solid(0x05070B, 0.94) };
            strip.Children.Add(_hints.At(0, 0, 36, 0, HorizontalAlignment.Right, VerticalAlignment.Center));
            Root.Children.Add(strip.At(h: HorizontalAlignment.Stretch, v: VerticalAlignment.Bottom));
            _watch.Tick += (_, _) => Check();
        }

        public override string Focused => _index < _windows.Count ? _windows[_index].Title : "";
        public int Count => _windows.Count;

        protected override void Opening()
        {
            var m = DisplayOf(ReturnTo);
            PlaceOn(m, m);
            _height = 1080;
            _width = m.Width / Unit(m);
            _windows = WindowManager.List();
            // Start on the window you would most likely want: the one before the current one.
            _index = _windows.Count > 1 && _windows[0].Handle == ReturnTo ? 1 : 0;
            _top = 0;
            _askForce = IntPtr.Zero;
        }

        protected override void Opened()
        {
            Build();
            _watch.Start();
            Root.Jump(OpacityProperty, 0);
            Root.Fade(1, 220);
        }

        protected override void Closed_() { _watch.Stop(); Clear(); }

        void Clear()
        {
            foreach (var c in _cards) if (c.Thumbnail != IntPtr.Zero) Native.DwmUnregisterThumbnail(c.Thumbnail);
            _cards.Clear();
            _canvas.Children.Clear();
        }

        /// <summary>Windows open, close and rename themselves while this is showing.</summary>
        void Check()
        {
            var now = WindowManager.List();
            if (now.Select(w => (w.Handle, w.Title, w.Minimized)).SequenceEqual(_windows.Select(w => (w.Handle, w.Title, w.Minimized)))) return;
            var selected = _index < _windows.Count ? _windows[_index].Handle : IntPtr.Zero;
            // Keep the order you are looking at; new windows go at the end.
            var order = _windows.Select(w => w.Handle).ToList();
            _windows = now.OrderBy(w => { var i = order.IndexOf(w.Handle); return i < 0 ? int.MaxValue : i; }).ToList();
            var keep = _windows.FindIndex(w => w.Handle == selected);
            _index = Math.Max(0, keep >= 0 ? keep : Math.Min(_index, _windows.Count - 1));
            Build();
        }

        void Build()
        {
            Clear();
            _empty.Visibility = _windows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _count.Text = _windows.Count == 0 ? "" : $"{_index + 1} of {_windows.Count}";
            _columns = _windows.Count <= 2 ? 2 : _windows.Count <= 4 ? 2 : 3;
            var rowsShown = _windows.Count <= 2 ? 1 : VisibleRows;
            var row = _index / _columns;
            _top = Math.Max(Math.Min(_top, row), row - rowsShown + 1);

            var w = (_width - Side * 2 - Gap * (_columns - 1)) / _columns;
            var h = Math.Min((_height - Top_ - Bottom_ - Gap * (rowsShown - 1)) / rowsShown, w * 0.62 + Caption);
            w = Math.Min(w, (h - Caption) * 1.9);
            var left = (_width - w * _columns - Gap * (_columns - 1)) / 2;
            var top = Top_ + (_height - Top_ - Bottom_ - h * rowsShown - Gap * (rowsShown - 1)) / 2;

            for (int i = _top * _columns; i < Math.Min(_windows.Count, (_top + rowsShown) * _columns); i++)
            {
                var card = Make(_windows[i], i, w, h);
                Canvas.SetLeft(card.Element, left + i % _columns * (w + Gap));
                Canvas.SetTop(card.Element, top + (i / _columns - _top) * (h + Gap));
                _canvas.Children.Add(card.Element);
                _cards.Add(card);
            }
            UpdateLayout();
            foreach (var c in _cards) Attach(c);
            Mark();
        }

        Card Make(AppWindow window, int index, double w, double h)
        {
            var item = App.Library.Find(window.ProcessPath, window.Aumid);
            var icon = new Tile(item ?? new LibraryItem { Id = "window", Name = window.Title, IconSource = window.ProcessPath }, App.Art, 44, 44, 10);
            var title = Ui.Text(window.Title, 23).At(58, v: VerticalAlignment.Center);
            title.MaxWidth = w - 70;
            var caption = new Grid { Height = Caption, VerticalAlignment = VerticalAlignment.Bottom };
            caption.Children.Add(icon.At(4, v: VerticalAlignment.Center));
            caption.Children.Add(title);
            var screen = new Border { Background = Theme.Slate, CornerRadius = new CornerRadius(Radius), Margin = new Thickness(0, 0, 0, Caption) };
            if (window.Minimized) screen.Child = Ui.Text("Minimized", 24, Theme.Dim).At(h: HorizontalAlignment.Center, v: VerticalAlignment.Center);
            var ring = new FocusRing(Radius);
            ring.Margin = new Thickness(ring.Margin.Left, ring.Margin.Top, ring.Margin.Right, ring.Margin.Bottom + Caption);
            var g = new Grid { Width = w, Height = h, Background = Theme.Clear };
            g.Children.Add(screen);
            g.Children.Add(caption);
            g.Children.Add(ring);
            g.MouseEnter += (_, _) => { _index = index; Mark(); };
            g.MouseLeftButtonUp += (_, _) => { _index = index; OnPad(PadButton.A, false); };
            return new Card { Window = window, Element = g, Ring = ring, Screen = screen };
        }

        void Attach(Card c)
        {
            if (c.Window.Minimized || Native.DwmRegisterThumbnail(Handle, c.Window.Handle, out c.Thumbnail) != 0) return;
            var dpi = Native.GetDpiForWindow(Handle) / 96.0;
            var box = c.Screen.TransformToAncestor(this).TransformBounds(new Rect(c.Screen.RenderSize));
            box.Scale(dpi, dpi);
            var inset = Inset * Unit(DisplayOf(Handle));
            box.Inflate(-inset, -inset);
            Native.DwmQueryThumbnailSourceSize(c.Thumbnail, out var size);
            if (size.X < 1 || size.Y < 1) return;
            var k = Math.Min(box.Width / size.X, box.Height / size.Y);
            double w = size.X * k, h = size.Y * k, x = box.X + (box.Width - w) / 2, y = box.Y + (box.Height - h) / 2;
            var t = new Native.THUMBNAIL { Flags = 1 | 4 | 8, Destination = new Native.RECT((int)x, (int)y, (int)(x + w), (int)(y + h)), Opacity = 255, Visible = true };
            Native.DwmUpdateThumbnailProperties(c.Thumbnail, ref t);
        }

        void Mark()
        {
            for (int i = 0; i < _cards.Count; i++) _cards[i].Ring.Set(_top * _columns + i == _index);
            _count.Text = _windows.Count == 0 ? "" : $"{_index + 1} of {_windows.Count}";
            if (_windows.Count == 0) { _hints.Set((PadButton.B, "Back")); return; }
            var asking = _askForce != IntPtr.Zero && _askForce == _windows[_index].Handle;
            _hints.Set((PadButton.A, "Switch to it"), (PadButton.X, "Close"), (PadButton.Y, asking ? "Press again to force close. Unsaved work is lost" : "Force close"), (PadButton.B, "Back"));
        }

        void Select(int index)
        {
            if (index < 0 || index >= _windows.Count) { Sfx.Edge(); return; }
            _index = index;
            _askForce = IntPtr.Zero;
            Sfx.Move();
            var row = _index / _columns;
            var rows = _windows.Count <= 2 ? 1 : VisibleRows;
            if (row < _top || row >= _top + rows) Build(); else Mark();
        }

        public override void OnPad(PadButton b, bool repeat)
        {
            switch (b)
            {
                case PadButton.Left: if (_index % _columns > 0) Select(_index - 1); else if (!repeat) Sfx.Edge(); return;
                case PadButton.Right: if (_index % _columns < _columns - 1) Select(_index + 1); else if (!repeat) Sfx.Edge(); return;
                case PadButton.Up: Select(_index - _columns); return;
                case PadButton.Down: Select(_index / _columns < (_windows.Count - 1) / _columns ? Math.Min(_index + _columns, _windows.Count - 1) : _windows.Count); return;
                case PadButton.View when !repeat: Select(_windows.Count == 0 ? 0 : (_index + 1) % _windows.Count); return;
                case PadButton.B when !repeat: Sfx.Back(); Dismiss(true); return;
            }
            if (repeat || _index >= _windows.Count) return;
            var window = _windows[_index];
            switch (b)
            {
                case PadButton.A: Sfx.Select(); WindowManager.Focus(window.Handle); Dismiss(false); return;
                case PadButton.X: Sfx.Select(); WindowManager.Close(window.Handle); return;
                case PadButton.Y:
                    Sfx.Select();
                    if (_askForce == window.Handle) { _askForce = IntPtr.Zero; App.ForceClose(window); }
                    else _askForce = window.Handle;
                    Mark();
                    return;
            }
        }
    }
}
