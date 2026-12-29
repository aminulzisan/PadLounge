using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using PadLounge.Control;
using PadLounge.UI;

namespace PadLounge.Tests
{
    /// <summary>
    /// Drives a running PadLounge with a simulated controller, against two invisible windows of its own.
    /// Nothing appears on the screen and no real mouse or key input is sent, so it is safe to run while using the PC.
    /// </summary>
    internal static class DesktopTest
    {
        const string A = "PadLounge test window A", B = "PadLounge test window B";

        sealed class Target : Form
        {
            public Target(string title, int x) { Text = title; StartPosition = FormStartPosition.Manual; Bounds = new System.Drawing.Rectangle(x, 200, 700, 460); Opacity = 0; }
            protected override bool ShowWithoutActivation => true;
            protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x20 | 0x80000; return p; } }     // clicks pass through
        }

        static StreamReader _reader;
        static StreamWriter _writer;
        static int _passed, _failed;

        static string Say(string command) { _writer.WriteLine(command); return _reader.ReadLine() ?? throw new Exception("PadLounge closed the connection"); }
        static string State(string name) => new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Say("state")).TryGetValue(name, out var v) ? v?.ToString() ?? "" : "";
        static void Press(params string[] buttons) { foreach (var b in buttons) { Say("press " + b); Thread.Sleep(40); } }

        static void Expect(string what, Func<bool> condition, int within = 1500)
        {
            var time = Stopwatch.StartNew();
            while (time.ElapsedMilliseconds < within)
            {
                if (condition()) { _passed++; Console.WriteLine("  ok    " + what); return; }
                Thread.Sleep(30);
            }
            _failed++;
            Console.WriteLine($"  FAIL  {what}   [{Say("state")}]");
        }

        static void ExpectSent(string what, string expected)
        {
            // The first word is the cursor position. What follows may arrive over several reads.
            var all = "";
            Expect(what + " sends " + expected, () => { var s = Say("sent"); all += s.Substring(s.IndexOf(' ') + 1); return all.Contains(expected); });
            if (!all.Contains(expected)) Console.WriteLine("        got: " + all);
        }

        static Native.RECT Seen(IntPtr h) { Native.DwmGetWindowAttribute(h, 9, out Native.RECT r, Marshal.SizeOf(typeof(Native.RECT))); return r; }
        /// <summary>Windows are moved without waiting for them, so give the last move time to land.</summary>
        static Native.RECT Settled(IntPtr h)
        {
            var last = Outer(h);
            for (int still = 0; still < 4; still++) { Thread.Sleep(30); var now = Outer(h); if (!Same(now, last)) still = -1; last = now; }
            return last;
        }

        /// <summary>With PADLOUNGE_SHOTS set to a folder, pictures of what PadLounge shows along the way are kept there.</summary>
        static void Shoot(string name)
        {
            var folder = Environment.GetEnvironmentVariable("PADLOUNGE_SHOTS");
            if (string.IsNullOrEmpty(folder)) return;
            Thread.Sleep(700);
            Say("shot " + Path.Combine(folder, name + ".png"));
        }

        static Native.RECT Outer(IntPtr h) { Native.GetWindowRect(h, out var r); return r; }
        static bool Same(Native.RECT a, Native.RECT b) => Math.Abs(a.Left - b.Left) < 2 && Math.Abs(a.Top - b.Top) < 2 && Math.Abs(a.Right - b.Right) < 2 && Math.Abs(a.Bottom - b.Bottom) < 2;

        public static int Run()
        {
            var ready = new ManualResetEvent(false);
            Target a = null, b = null;
            var ui = new Thread(() =>
            {
                a = new Target(A, 300); b = new Target(B, 500);
                b.Show(); a.Show();
                ready.Set();
                Application.Run();
            }) { IsBackground = true };
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ready.WaitOne();
            IntPtr ha = Native.FindWindow(null, A), hb = Native.FindWindow(null, B);

            using var pipe = new NamedPipeClientStream("PadLoungeSim");
            try { pipe.Connect(3000); }
            catch (TimeoutException) { Console.WriteLine("Start PadLounge first: dist\\PadLounge.exe --offscreen --data <empty folder>"); return 2; }
            _reader = new StreamReader(pipe);
            _writer = new StreamWriter(pipe) { AutoFlush = true };
            var time = Stopwatch.StartNew();
            try
            {
                Mouse();
                Windows(a, ha);
                Typing();
                Switching(ha, hb);
                Overlays();
                OtherGamepad();
            }
            catch (Exception ex) { _failed++; Console.WriteLine("  FAIL  stopped: " + ex.Message); }
            finally { try { Say("hid off"); Say("release"); Say("connect"); } catch (IOException) { } }
            Console.WriteLine($"{_passed} passed, {_failed} failed in {time.ElapsedMilliseconds} ms");
            return _failed == 0 ? 0 : 1;
        }

        /// <summary>
        /// The same thing for real: PadLounge full screen, real focus changes, real key presses and clicks into a small window of this test.
        /// It takes the screen for about ten seconds, and gives up if anything else comes to the front.
        /// </summary>
        public static int RunReal(string exe, string data)
        {
            var user = Native.GetForegroundWindow();
            var cursor = Cursor.Position;
            int clicks = 0, menus = 0;
            TextBox box = null; Button button = null; Form form = null;
            var ready = new ManualResetEvent(false);
            var ui = new Thread(() =>
            {
                form = new Form { Text = A, StartPosition = FormStartPosition.Manual, Bounds = new System.Drawing.Rectangle(300, 200, 700, 460) };
                box = new TextBox { Left = 30, Top = 30, Width = 500 };
                button = new Button { Left = 30, Top = 100, Width = 300, Height = 120, Text = "Click" };
                button.Click += (_, _) => clicks++;
                button.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) menus++; };
                form.Controls.Add(box); form.Controls.Add(button);
                form.Shown += (_, _) => ready.Set();
                Application.Run(form);
            }) { IsBackground = true };
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ready.WaitOne();
            var h = Native.FindWindow(null, A);
            T On<T>(Func<T> f) => (T)form.Invoke(f);

            using var process = Process.Start(new ProcessStartInfo(exe, "--sim --data \"" + data + "\"") { UseShellExecute = false });
            var time = Stopwatch.StartNew();
            using var pipe = new NamedPipeClientStream("PadLoungeSim");
            try
            {
                pipe.Connect(8000);
                _reader = new StreamReader(pipe);
                _writer = new StreamWriter(pipe) { AutoFlush = true };
                Expect("PadLounge starts full screen and in front", () => State("homeActive") == "True", 5000);
                Thread.Sleep(600);
                Say("shot " + Path.Combine(data, "real-home.png"));
                Say("front " + A);
                Expect("it hands the screen to another window", () => Native.GetForegroundWindow() == h && State("mode") == "Desktop");
                On(() => box.Focus()); Thread.Sleep(100);
                Press("Y"); Expect("Y opens the keyboard", () => State("keyboard") != "");
                Go("h"); Press("A"); Go("i"); Press("A");
                Expect("typed letters arrive in the text box", () => On(() => box.Text) == "hi");
                Press("X"); Expect("backspace too", () => On(() => box.Text) == "h");
                Expect("and the window keeps focus", () => Native.GetForegroundWindow() == h);
                Press("B"); Expect("B closes the keyboard", () => State("keyboard") == "");
                Cursor.Position = On(() => button.PointToScreen(new System.Drawing.Point(150, 60))); Thread.Sleep(100);
                Press("A"); Expect("A clicks the button under the cursor", () => clicks == 1);
                Press("X"); Expect("X right-clicks it", () => menus == 1);
                var at = Cursor.Position;
                Say("stick L 1 0"); Thread.Sleep(150); Say("stick L 0 0");
                Expect("the left stick moves the real cursor", () => Cursor.Position.X > at.X + 40);
                Say("down R2"); Thread.Sleep(80); Press("Left");
                Expect("the window snaps to the left half", () => Same(Seen(h), SnapLogic.Area(SnapZone.Left, WindowManager.WorkArea(h))));
                Say("up R2"); Thread.Sleep(100);
                Press("Guide"); Expect("a tap opens the Control Center over it", () => State("center") != "");
                Thread.Sleep(300); Press("B");
                Expect("B returns to the window", () => Native.GetForegroundWindow() == h);
                Say("press Guide 700"); Expect("holding goes Home", () => State("homeActive") == "True");
            }
            catch (Exception ex) { _failed++; Console.WriteLine("  FAIL  stopped: " + ex.Message); }
            try { Say("release"); Say("exit"); } catch (Exception) { }
            if (!process.WaitForExit(4000)) { process.Kill(); _failed++; Console.WriteLine("  FAIL  PadLounge did not exit"); }
            else { _passed++; Console.WriteLine("  ok    PadLounge exits cleanly"); }
            Cursor.Position = cursor;
            Native.SetForegroundWindow(user);
            Console.WriteLine($"{_passed} passed, {_failed} failed in {time.ElapsedMilliseconds} ms");
            return _failed == 0 ? 0 : 1;
        }

        static int CursorX() => int.Parse(Say("sent").Split(' ')[0].Substring(7).Split(',')[0]);

        static void Mouse()
        {
            Console.WriteLine("Mouse and keys");
            Say("front " + A);
            Expect("an app in front gives the pad to the mouse", () => State("mode") == "Desktop");
            Say("sent");
            Press("A"); ExpectSent("A", "mouse:2 mouse:4");
            Press("X"); ExpectSent("X", "mouse:8 mouse:16");
            Press("B"); ExpectSent("B", "down:27 up:27");
            Press("Up"); ExpectSent("D-pad", "down:38 up:38");
            Press("Menu"); ExpectSent("Menu", "down:13 up:13");
            Say("stick R 0 -0.8"); Thread.Sleep(150); Say("stick R 0 0"); ExpectSent("right stick down", "wheel:-");

            int Travel(string stick) { var from = CursorX(); Say("stick L " + stick); Thread.Sleep(200); Say("stick L 0 0"); Thread.Sleep(40); return CursorX() - from; }
            // An earlier run may have left the cursor against the right edge, where it cannot move.
            Say("stick L -1 0"); for (int i = 0; i < 60 && CursorX() > 300; i++) Thread.Sleep(50); Say("stick L 0 0"); Thread.Sleep(40);
            int full = Travel("1 0"), half = Travel("-0.5 0");
            Expect($"left stick moves the cursor ({full} and {half} px)", () => full > 100 && half < -5 && -half < full / 2);
            Say("down L2"); Thread.Sleep(60);
            var slow = Travel("1 0");
            Say("up L2");
            Expect($"holding the left trigger slows it down ({slow} px)", () => slow > 5 && slow < full / 2);

            Say("sent"); Say("down A"); Thread.Sleep(60); Say("disconnect");
            ExpectSent("a controller that dies while dragging", "mouse:2 mouse:4");
            Shoot("toast");
            Say("release"); Say("connect"); Thread.Sleep(600);
        }

        static void Windows(Form form, IntPtr h)
        {
            Console.WriteLine("Moving windows");
            var work = WindowManager.WorkArea(h);
            Native.RECT Zone(SnapZone z) => SnapLogic.Area(z, work);
            Say("down R2");
            Expect("holding the right trigger shows the window controls", () => State("windowLayer") == "True");
            Shoot("controls");

            var start = Settled(h);
            Say("stick L 0.7 0"); Thread.Sleep(200); Say("stick L 0 0");
            Expect("left stick moves the window without resizing it", () => Outer(h).Left > start.Left + 40 && Outer(h).Width == start.Width && Outer(h).Top == start.Top);
            start = Settled(h);
            Say("stick R 0.7 -0.7"); Thread.Sleep(200); Say("stick R 0 0");
            var end = Settled(h);
            Expect($"right stick resizes it from its corner ({end.Width - start.Width} and {end.Height - start.Height} px)", () => end.Width > start.Width + 40 && end.Height > start.Height + 40 && end.Left == start.Left && end.Top == start.Top);

            Press("Left"); Expect("snap left half", () => Same(Seen(h), Zone(SnapZone.Left)));
            Press("Up"); Expect("then top left corner", () => Same(Seen(h), Zone(SnapZone.TopLeft)));
            Press("Right"); Expect("then top right corner", () => Same(Seen(h), Zone(SnapZone.TopRight)));
            Press("Down"); Expect("then right half", () => Same(Seen(h), Zone(SnapZone.Right)));
            Press("Left"); Expect("then back to a floating window", () => Same(Seen(h), Zone(SnapZone.None)));
            Say("stick L 1 1"); Thread.Sleep(120); Say("stick L 0 0"); Settled(h);
            Press("X"); Expect("center", () => { var r = Outer(h); return Math.Abs(r.Left + r.Right - work.Left - work.Right) < 4 && Math.Abs(r.Top + r.Bottom - work.Top - work.Bottom) < 4; });

            var user = Native.GetForegroundWindow();
            var before = Outer(h);
            Press("A"); Expect("maximize", () => Native.IsZoomed(h));
            Press("A"); Expect("and restore", () => !Native.IsZoomed(h) && Same(Outer(h), before));
            Press("Y"); Expect("minimize", () => Native.IsIconic(h));
            // Maximizing may bring a window forward, so hand focus back to whatever was in use.
            if (Native.GetForegroundWindow() == h) Native.SetForegroundWindow(user);
            Native.ShowWindow(h, 4);                                     // restore without activating
            Say("up R2");
            Expect("letting go hides the window controls", () => State("windowLayer") == "False");
        }

        static void Go(string key)
        {
            var rows = KeyboardLayout.Rows(KeyPage.Letters, "QWERTY", true);
            (int Row, int Column) Find(string text)
            {
                for (int r = 0; r < rows.Length; r++) for (int c = 0; c < rows[r].Length; c++) if (rows[r][c].Text == text) return (r, c);
                throw new Exception("no key " + text);
            }
            for (int i = 0; i < 30; i++)
            {
                var at = Find(State("keyboard").Split(new[] { " > " }, StringSplitOptions.None)[1]);
                var to = Find(key);
                if (at == to) return;
                Press(at.Row > to.Row ? "Up" : at.Row < to.Row ? "Down" : at.Column < to.Column ? "Right" : "Left");
            }
            throw new Exception("could not reach key " + key);
        }

        static void Typing()
        {
            Console.WriteLine("Typing");
            Say("front " + A); Thread.Sleep(100);
            Press("Y"); Expect("Y opens the keyboard", () => State("keyboard") != "");
            Shoot("keyboard");
            Say("sent");
            Go("h"); Press("A"); ExpectSent("choosing h", "text:h");
            Go("i"); Press("A"); ExpectSent("choosing i", "text:i");
            Press("Y"); ExpectSent("Y", "text:  ");
            Say("down L2"); Thread.Sleep(60); Press("A"); Say("up L2"); ExpectSent("left trigger with a letter", "text:I");
            Press("X"); ExpectSent("X", "down:8 up:8");
            Press("L1"); ExpectSent("left bumper", "down:37 up:37");
            Expect("the app keeps focus while typing", () => State("front") == A);
            Press("R2"); ExpectSent("right trigger", "down:13 up:13");
            Expect("and closes the keyboard", () => State("keyboard") == "");
        }

        static void Switching(IntPtr ha, IntPtr hb)
        {
            Console.WriteLine("Switching and closing");
            Press("View"); Expect("View opens the switcher", () => State("switcher") != "");
            for (int i = 0; i < 40 && !State("switcher").Contains(B); i++) Press("View");
            Expect("the other window is in it", () => State("switcher").Contains(B));
            Press("A"); Expect("A brings it to the front", () => State("front") == B && State("switcher") == "");
            Say("down R2"); Thread.Sleep(80); Press("B"); Say("up R2");
            Expect("right trigger with B closes it", () => !Native.IsWindow(hb));
            Expect("and leaves other windows alone", () => Native.IsWindow(ha));
            Say("front " + A);
        }

        static void Overlays()
        {
            Console.WriteLine("Control Center and Home");
            Press("Guide"); Expect("a tap opens the Control Center", () => State("center") != "");
            Shoot("center");
            Expect("which takes over the controller", () => State("mode") == "Launcher");
            Press("B"); Expect("B goes back to the app", () => State("center") == "" && State("front") == A && State("mode") == "Desktop");
            Say("press View+Menu"); Expect("View and Menu together do the same", () => State("center") != "");
            Press("Guide"); Expect("a second tap closes it", () => State("center") == "");
            Say("press Guide 700"); Expect("holding goes Home", () => State("homeActive") == "True" && State("mode") == "Launcher");
        }

        // ---- A gamepad of another brand, with its buttons in an order nobody would guess ----------------------------

        static void Hid(string reading, int ms = 70) { Say("hid " + reading); Thread.Sleep(ms); Say("hid 0 0 0.5 0.5 0.5 0.5"); Thread.Sleep(60); }
        static string Held(int button) => (1 << button) + " 0 0.5 0.5 0.5 0.5";

        static void OtherGamepad()
        {
            Console.WriteLine("A gamepad of another brand");
            if (State("modal") != "") Press("B");
            Say("hid 0 0 0.5 0.5 0.5 0.5"); Thread.Sleep(60);
            Hid(Held(11));                                               // it counts from its first button on
            Expect("it is noticed, with a hint about its buttons", () => State("toast").Contains("Settings, Controller"));

            Press("Up", "Left", "Left", "Left", "Left", "Right", "Right", "A");
            Expect("Settings opens", () => State("page") == "SettingsScreen");
            Press("Down", "Right", "Down");
            Expect("and offers to set its buttons up", () => State("focused") == "Controller > Set up the buttons");
            Shoot("controller-settings");
            Press("A");
            Expect("which asks for the first button", () => State("modal") == "PadSetupScreen" && State("focused") == "Press the bottom button");
            if (State("modal") != "PadSetupScreen") throw new Exception("the setup did not open");
            Thread.Sleep(450);
            Hid(Held(9)); Expect("and goes on after an answer", () => State("focused") == "Press the right-hand button");
            Shoot("setup-button");
            Hid(Held(9)); Expect("the same button counts only once, so it skips here", () => State("focused") == "Press the left-hand button");
            Press("B"); Expect("back returns to the question before", () => State("focused") == "Press the right-hand button");
            foreach (var b in new[] { 8, 7, 6 }) Hid(Held(b));
            foreach (var hat in new[] { 1, 4, 8, 2 }) Hid("0 " + hat + " 0.5 0.5 0.5 0.5");
            Expect("four buttons and four directions later it asks for the shoulders", () => State("focused") == "Press the left shoulder button");
            foreach (var b in new[] { 5, 4, 3, 2, 1, 0, 11, 10 }) Hid(Held(b));
            Expect("then the logo button", () => State("focused") == "Press the logo button");
            Hid(Held(9)); Expect("which its confirm button skips", () => State("focused") == "Push the left stick right");
            Shoot("setup-stick");
            foreach (var push in new[] { "1 0.5 0.5 0.5", "0.5 0 0.5 0.5", "0.5 0.5 1 0.5", "0.5 0.5 0.5 0" }) Hid("0 0 " + push);
            Expect("and it finishes", () => State("focused") == "Finished");
            Shoot("setup-done");
            Expect("by itself", () => State("modal") == "", 3000);

            Hid("0 1 0.5 0.5 0.5 0.5"); Hid(Held(9));
            Expect("its confirm button now confirms", () => State("modal") == "PadTester");
            Shoot("tester");
            Hid(Held(8), 1200); if (State("modal") != "") Press("B");
            Hid("0 4 0.5 0.5 0.5 0.5"); Hid("0 4 0.5 0.5 0.5 0.5");
            Expect("the automatic buttons are one choice away", () => State("focused") == "Controller > Go back to automatic buttons");
            Shoot("controller-settings-own");
            Hid(Held(9)); Thread.Sleep(200); Hid(Held(9));
            Expect("and the old order is back", () => State("modal") == "" && State("focused").StartsWith("Controller > "));
            Say("hid off"); Expect("unplugging it is noticed", () => State("toast") == "Game controller disconnected");
            Press("B", "B", "B");
        }
    }
}
