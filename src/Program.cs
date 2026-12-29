using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PadLounge.Control;
using PadLounge.Core;
using PadLounge.Input;
using PadLounge.UI;

namespace PadLounge
{
    internal static class Program
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

        [STAThread]
        static int Main(string[] args)
        {
            var options = Options.Parse(args);
            Directory.CreateDirectory(options.DataDir);
            var name = "Local\\PadLounge" + (options.Simulate ? ".Sim" : "");

            // An elevated copy and a normal one must still find each other, so say exactly who may use these.
            var user = WindowsIdentity.GetCurrent().User;
            var mutexRules = new MutexSecurity();
            mutexRules.AddAccessRule(new MutexAccessRule(user, MutexRights.FullControl, AccessControlType.Allow));
            var eventRules = new EventWaitHandleSecurity();
            eventRules.AddAccessRule(new EventWaitHandleAccessRule(user, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            using var mutex = new Mutex(false, name + ".Running", out _, mutexRules);
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show", out _, eventRules);

            if (!Acquire(mutex, options.Startup ? 5000 : 0))
            {
                AllowSetForegroundWindow(-1);
                show.Set();
                return 0;
            }
            Log.Open(options.DataDir);
            try { return Run(options, show); }
            finally { mutex.ReleaseMutex(); }
        }

        static bool Acquire(Mutex mutex, int wait)
        {
            try { return mutex.WaitOne(wait); }
            catch (AbandonedMutexException) { return true; }      // the previous copy crashed
        }

        static int Run(Options options, EventWaitHandle show)
        {
            SimPad pad = null;
            if (options.Simulate)
            {
                SystemActions.DryRun = true;
                TestGuard.Active = true;
                TestGuard.OffScreen = options.OffScreen;
                pad = new SimPad();
            }

            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var app = new LoungeApp(options, pad);
            application.DispatcherUnhandledException += (_, e) => { Log.Error("User interface", e.Exception); app.ReleaseHeldKeys(); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Error("Crash", e.ExceptionObject as Exception); app.ReleaseHeldKeys(); };

            application.Startup += (_, _) =>
            {
                try { app.Start(); }
                catch (Exception ex)
                {
                    Log.Error("Startup", ex);
                    MessageBox.Show("PadLounge could not start.\n\n" + ex.Message + "\n\nDetails are in " + Path.Combine(options.DataDir, "padlounge.log"), "PadLounge", MessageBoxButton.OK, MessageBoxImage.Error);
                    application.Shutdown(1);
                    return;
                }
                if (pad == null) return;
                pad.Query = (command, argument) => (string)application.Dispatcher.Invoke(new Func<string>(() => Answer(app, command, argument)));
                pad.Listen();
            };

            var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => application.Dispatcher.BeginInvoke(new Action(() => { if (!app.Exiting) app.ShowHome(); })), null, -1, false);
            var code = application.Run();
            wait.Unregister(null);
            return code;
        }

        // ---- Answers for the simulated controller ----------------------------------------------------------------

        static string Answer(LoungeApp app, string command, string argument)
        {
            switch (command)
            {
                case "state": return new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(app.DescribeState());
                case "shot": Picture(app.VisibleWindow, argument); return "ok";
                case "frames": return Frames(argument);
                case "toast": app.Notify(PadLounge.UI.Icon.Info, argument); return "ok";
                case "hid": return Generic(app, argument);
                case "sent": return TestGuard.TakeSent();
                case "front": WindowManager.Focus(Native.FindWindow(null, argument)); return "ok";       // only ever a test window: others are locked
                case "exit": app.Exit(); return "ok";
                default: return "unknown command";
            }
        }

        static HidPad _generic;

        /// <summary>"hid 3 0 0.5 0.5 0.5 0.5" is a gamepad without a known layout: buttons as a number, directions, then X, Y, Z and Rz. "hid off" unplugs it.</summary>
        static string Generic(LoungeApp app, string argument)
        {
            if (argument == "off") { _generic?.Close(); _generic = null; return "ok"; }
            var p = argument.Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var r = new HidReading { Buttons = (ulong)p[0], Hat = (int)p[1] };
            r[HidAxis.X] = p[2]; r[HidAxis.Y] = p[3]; r[HidAxis.Z] = p[4]; r[HidAxis.Rz] = p[5];
            if (_generic == null) app.Input.Add(_generic = new HidPad("sim-hid", null, 0, null, PadLayout.Classic, "Game controller", "0000:0000", app.Settings.PadMapFor("0000:0000")));
            _generic.Accept(r);
            return "ok";
        }

        static readonly List<double> Gaps = new List<double>();
        static TimeSpan _frame;

        /// <summary>"frames start", some presses, then "frames stop": how evenly the screen was redrawn in between.</summary>
        static string Frames(string argument)
        {
            CompositionTarget.Rendering -= Frame;
            if (argument == "start") { Gaps.Clear(); _frame = TimeSpan.Zero; CompositionTarget.Rendering += Frame; return "ok"; }
            if (Gaps.Count == 0) return "no frames";
            var sorted = Gaps.OrderBy(g => g).ToList();
            return FormattableString.Invariant($"{Gaps.Count} frames, {1000 / Gaps.Average():0} per second, middle {sorted[sorted.Count / 2]:0.0} ms, worst {sorted[sorted.Count - 1]:0} ms, {Gaps.Count(g => g > 34)} over 34 ms");
        }

        static void Frame(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == _frame) return;
            if (_frame != TimeSpan.Zero) Gaps.Add((now - _frame).TotalMilliseconds);
            _frame = now;
        }

        /// <summary>Draws one of PadLounge's own windows to a file. Other programs on the screen are never included.</summary>
        static void Picture(Window window, string file)
        {
            var visual = (FrameworkElement)window.Content;
            var dpi = VisualTreeHelper.GetDpi(window);
            int w = (int)Math.Round(window.ActualWidth * dpi.DpiScaleX), h = (int)Math.Round(window.ActualHeight * dpi.DpiScaleY);
            var picture = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var dc = back.RenderOpen())
            {
                if (!window.AllowsTransparency) dc.DrawRectangle(Theme.Solid(0x2B3140), null, new Rect(0, 0, window.ActualWidth, window.ActualHeight));
                if (window.Background is { } own) dc.DrawRectangle(own, null, new Rect(0, 0, window.ActualWidth, window.ActualHeight));
            }
            picture.Render(back);
            picture.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using var stream = File.Create(file);
            encoder.Save(stream);
        }
    }
}
