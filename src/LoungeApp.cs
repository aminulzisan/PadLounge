using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PadLounge.Control;
using PadLounge.Core;
using PadLounge.Input;
using PadLounge.Library;
using PadLounge.UI;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Symbols = PadLounge.UI.Icon;

namespace PadLounge
{
    /// <summary>Owns every service and window, and sends each controller event to whoever should have it.</summary>
    internal sealed class LoungeApp
    {
        public readonly Options Options;
        public readonly Settings Settings;
        public readonly InputService Input;
        public readonly LibraryService Library;
        public readonly ArtService Art;
        public readonly ForegroundWatcher Watcher;
        public HomeWindow Home { get; private set; }
        public bool Exiting { get; private set; }

        readonly Dispatcher _ui;
        readonly DesktopDriver _driver;
        readonly DispatcherTimer _save, _refresh;
        readonly long _started = Clock.Ms;
        ControlCenter _center;
        Switcher _switcher;
        KeyboardWindow _keyboard;
        WindowHud _hud;
        Toast _toast;
        Forms.NotifyIcon _tray;
        IntPtr _returnTo;

        // Shared with the controller thread.
        PadMode _mode = PadMode.Desktop;
        volatile bool _keyboardOpen;
        int _pending;
        volatile string _lastGame;
        long _lastGameSeen;

        public LoungeApp(Options options, SimPad simulated)
        {
            Options = options;
            _ui = Dispatcher.CurrentDispatcher;
            Settings = Settings.Load(options.DataDir);
            Library = new LibraryService(options.DataDir, options.Demo);
            Art = new ArtService(options.DataDir, _ui);
            Input = new InputService(Settings, simulated);
            Watcher = new ForegroundWatcher(RuleFor);
            _driver = new DesktopDriver(Settings);
            _save = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => { _save.Stop(); Settings.Save(); }, _ui) { IsEnabled = false };
            _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => { _refresh.Stop(); Home?.RefreshPages(); }, _ui) { IsEnabled = false };
            _launchWatch = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) => WatchLaunch(), _ui) { IsEnabled = false };
        }

        // ---- Start and stop --------------------------------------------------------------------------------------

        public void Start()
        {
            ApplySettings();
            Home = new HomeWindow(this);
            _center = new ControlCenter(this);
            _switcher = new Switcher(this);
            _keyboard = new KeyboardWindow(this);
            _hud = new WindowHud(this);
            _toast = new Toast(this);

            Library.Changed += () => Ui(_refresh.Start);
            Library.Scanned += () => Art.Warm(Library.All(ItemKind.Game).Concat(Library.All(ItemKind.App)).Where(i => i.Cover == null && !string.IsNullOrEmpty(i.IconSource)).Select(i => i.IconSource).ToList());
            Library.RunningChanged += (item, running) => Ui(() => OnRunning(item, running));
            Home.Deactivated += (_, _) => EndLaunchScreen();
            Home.Open(new HomeScreen(this));
            Home.Show();
            Watcher.HomeWindow = Home.Handle;
            WindowManager.Focus(Home.Handle);
            if (!Settings.SeenWelcome) Home.OpenModal(new ControlsGuide(this, true));

            Watcher.Blocked += title => Ui(() => Notify(Symbols.Shield, $"{title} runs as administrator, so Windows blocks the controller there. Restart PadLounge as administrator in Settings to use it."));
            _driver.KeyboardRequested += () => Ui(ToggleKeyboard);
            _driver.SwitcherRequested += () => Ui(ShowSwitcher);
            _driver.HomeRequested += () => Ui(ShowHome);
            _driver.WindowLayerChanged += on => Ui(() => _hud.Set(on));
            _driver.Clicked += OnClicked;
            Input.ConnectionChanged += (pad, on) => Ui(() => OnConnection(pad, on));
            Input.ActivePadChanged += () => Ui(() => { ApplyGlyphs(); Home.UpdateStatus(); });
            Input.Frame += OnFrame;
            Input.Start();
            Library.Start();
            ReadBrightness(null);

            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.SessionEnding += OnSessionEnding;
            if (!TestGuard.OffScreen) CreateTray();
            Log.Info("Started" + (SystemActions.IsAdministrator ? " as administrator" : ""));
        }

        void CreateTray()
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open PadLounge", null, (_, _) => ShowHome());
            menu.Items.Add("Exit", null, (_, _) => Exit());
            _tray = new Forms.NotifyIcon { Icon = LoadIcon(), Text = "PadLounge", ContextMenuStrip = menu, Visible = true };
            _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowHome(); };
        }

        static System.Drawing.Icon LoadIcon()
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("padlounge.ico");
            return stream == null ? SystemIcons.Application : new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        }

        void OnDisplayChanged(object sender, EventArgs e) => Ui(() => { _center.Dismiss(false); _switcher.Dismiss(false); _keyboard.CloseKeyboard(); Home.Place(); });

        void OnSessionEnding(object sender, SessionEndingEventArgs e) => _ui.Invoke(Exit);

        public void Exit()
        {
            if (Exiting) return;
            Exiting = true;
            Log.Info("Exiting");
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.SessionEnding -= OnSessionEnding;
            Input.Dispose();
            ReleaseHeldKeys();
            Settings.Save();
            Library.Dispose();
            Art.Dispose();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Home?.CloseForGood();
            Application.Current?.Shutdown();
        }

        /// <summary>Never leave a mouse button or key held down, whatever went wrong.</summary>
        public void ReleaseHeldKeys()
        {
            try { _driver.ReleaseAll(); } catch (Exception ex) { Log.Error("Releasing keys", ex); }
        }

        public void RestartAsAdministrator() => Task.Run(() =>
        {
            if (SystemActions.RestartAsAdministrator()) Ui(Exit);
        });

        void Ui(Action action)
        {
            if (!Exiting) _ui.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (!Exiting) action(); }));
        }

        // ---- Controller events (polling thread) ------------------------------------------------------------------

        void OnFrame(PadFrame frame)
        {
            foreach (var e in frame.Events)
            {
                if (e.Kind == PadEventKind.GuideTap) Ui(ToggleControlCenter);
                else if (e.Kind == PadEventKind.GuideHold) Ui(OnGuideHeld);
            }

            var mode = Watcher.Evaluate(frame.Now);
            if (mode != _mode)
            {
                _mode = mode;
                _driver.ReleaseAll();
                // Hand PadLounge's memory back to Windows while a game runs. It pages back in when needed.
                if (mode == PadMode.Game) Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
            }
            Input.LowPower = mode == PadMode.Game && !_keyboardOpen;

            switch (mode)
            {
                case PadMode.Launcher: Forward(frame, OnOwnPad); break;
                case PadMode.Desktop when !_keyboardOpen: _driver.Process(frame); break;
                case PadMode.Desktop: _driver.ProcessPointer(frame); Forward(frame, OnKeyboardPad); break;
                case PadMode.Game when _keyboardOpen: Forward(frame, OnKeyboardPad); break;
            }
        }

        void Forward(PadFrame frame, Action<PadEvent> target)
        {
            foreach (var e in frame.Events)
            {
                if (e.Kind is PadEventKind.GuideTap or PadEventKind.GuideHold || e.Button is PadButton.Guide) continue;
                // Held directions must never queue up behind a slow frame and overshoot.
                if (e.Kind == PadEventKind.Repeat && Volatile.Read(ref _pending) > 2) continue;
                var sent = Settings.SwapConfirm ? new PadEvent(e.Kind, e.Button.Swap()) : e;
                Interlocked.Increment(ref _pending);
                _ui.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    Interlocked.Decrement(ref _pending);
                    if (!Exiting) target(sent);
                }));
            }
        }

        // ---- Controller events (UI thread) -----------------------------------------------------------------------

        void OnOwnPad(PadEvent e)
        {
            var overlay = _switcher.IsOpen ? _switcher : _center.IsOpen ? (ActiveOverlay)_center : null;
            if (overlay == null) { Home.OnPad(e); return; }
            if (e.Kind is PadEventKind.Press or PadEventKind.Repeat) overlay.OnPad(e.Button.AsDirection(), e.Kind == PadEventKind.Repeat);
        }

        void OnKeyboardPad(PadEvent e)
        {
            if (_keyboard.IsOpen && e.Kind is PadEventKind.Press or PadEventKind.Repeat) _keyboard.OnPad(e.Button.AsDirection(), e.Kind == PadEventKind.Repeat);
        }

        void OnGuideHeld()
        {
            if (WindowManager.Front == Home.Handle && !_center.IsOpen && !_switcher.IsOpen) Home.GoToFirstPage();
            else ShowHome();
        }

        public void ToggleControlCenter()
        {
            if (_center.IsOpen) { Sfx.Back(); _center.Dismiss(true); return; }
            Open(_center);
            Input.Pulse(0.35f, 60);
        }

        public void ShowSwitcher() { if (!_switcher.IsOpen) Open(_switcher); }

        void Open(ActiveOverlay overlay)
        {
            _keyboard.CloseKeyboard();
            // Going from one overlay to another still returns to the app you came from.
            var front = WindowManager.Front;
            if (front != _center.Handle && front != _switcher.Handle) _returnTo = front;
            overlay.Open(_returnTo);
            if (overlay != _center) _center.Dismiss(false);
            if (overlay != _switcher) _switcher.Dismiss(false);
        }

        public void OverlaysChanged()
        {
            Watcher.OwnInput = _center.IsOpen || _switcher.IsOpen;
            _keyboardOpen = _keyboard.IsOpen;
        }

        public void HomeActivated()
        {
            _keyboard?.CloseKeyboard();
            _hud?.Set(false);
            _refresh.Start();
        }

        public void ShowHome()
        {
            if (WindowManager.Front != Home.Handle && !WindowManager.IsOwn(WindowManager.Front)) Home.Return();
            if (Home.WindowState == WindowState.Minimized) Home.WindowState = WindowState.Normal;
            WindowManager.Focus(Home.Handle);
            _center.Dismiss(false);
            _switcher.Dismiss(false);
            _launchItem = null;
        }

        public void ShowPower()
        {
            ShowHome();
            Home.GoToFirstPage();
            Home.OpenModal(PowerMenu.Create(this));
        }

        public void ShowDesktop()
        {
            _center.Dismiss(false);
            _switcher.Dismiss(false);
            Home.Minimize();
            if (SystemActions.DryRun) return;
            Task.Run(() =>
            {
                try
                {
                    var type = Type.GetTypeFromProgID("Shell.Application");
                    type.InvokeMember("MinimizeAll", BindingFlags.InvokeMethod, null, Activator.CreateInstance(type), null);
                }
                catch (Exception ex) { Log.Error("Show desktop", ex); }
            });
        }

        // ---- Keyboard --------------------------------------------------------------------------------------------

        /// <param name="field">Where the text box is on screen, when known.</param>
        public void OpenKeyboard(Native.RECT? field)
        {
            if (WindowManager.Front != Home.Handle) { _keyboard.Open(field); return; }
            // On PadLounge's own screens the only thing to type is a search, and that page has a keyboard of its own.
            if (Home.Page is not SearchScreen) { Home.GoToFirstPage(); Home.Open(new SearchScreen(this)); }
        }

        void ToggleKeyboard() { if (_keyboard.IsOpen) _keyboard.CloseKeyboard(); else OpenKeyboard(null); }

        void OnClicked()
        {
            if (!Settings.AutoKeyboard || _keyboardOpen) return;
            TextFieldDetector.CheckAfterClick(field => Ui(() =>
            {
                if (!_keyboard.IsOpen && !_center.IsOpen && !_switcher.IsOpen && !WindowManager.IsOwn(WindowManager.Front)) _keyboard.Open(field);
            }));
        }

        // ---- Settings --------------------------------------------------------------------------------------------

        public void SettingsChanged()
        {
            ApplySettings();
            _save.Stop();
            _save.Start();
        }

        void ApplySettings()
        {
            Sfx.Enabled = Settings.Sounds;
            Theme.ReduceMotion = Settings.ReduceMotion;
            Theme.SetAccent(Settings.Highlight);
            ApplyGlyphs();
        }

        void ApplyGlyphs() => Glyphs.Set(
            Settings.Glyphs switch { "Xbox" => PadFamily.Xbox, "PlayStation" => PadFamily.PlayStation, _ => Input.Active?.Family ?? Glyphs.Family },
            Settings.SwapConfirm);

        // ---- Brightness ------------------------------------------------------------------------------------------

        int _wantedBrightness, _brightnessBusy;

        /// <summary>From 0 to 100, or -1 when this display cannot be dimmed by software.</summary>
        public int Brightness { get; private set; } = -1;

        public void ReadBrightness(Action done) => Task.Run(() =>
        {
            var value = SystemActions.GetBrightness();
            Ui(() => { Brightness = value; done?.Invoke(); });
        });

        /// <summary>Changing brightness is slow, so quick presses are combined into the latest value.</summary>
        public void SetBrightness(int value)
        {
            Brightness = value;
            Volatile.Write(ref _wantedBrightness, value);
            if (Interlocked.Exchange(ref _brightnessBusy, 1) == 1) return;
            Task.Run(() =>
            {
                int applied;
                do
                {
                    applied = Volatile.Read(ref _wantedBrightness);
                    SystemActions.SetBrightness(applied);
                    Interlocked.Exchange(ref _brightnessBusy, 0);
                }
                while (applied != Volatile.Read(ref _wantedBrightness) && Interlocked.Exchange(ref _brightnessBusy, 1) == 0);
            });
        }

        // ---- Messages and screenshots ----------------------------------------------------------------------------

        public void Notify(string icon, string text) => _toast.Say(icon, text, 2.6 + text.Length / 22.0);

        public void TakeScreenshot()
        {
            After(350, () =>
            {
                Injector.Tap(Vk.PrintScreen, Vk.LWin);
                After(900, () => Notify(Symbols.Camera, "Saved in Pictures, in the Screenshots folder"));
            });
        }

        void After(int ms, Action action)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); if (!Exiting) action(); };
            timer.Start();
        }

        void OnConnection(IPad pad, bool connected)
        {
            Home.UpdateStatus();
            if (pad is HidPad) Home.RefreshPages();
            Log.Info($"{pad.Name}{PadModels.Numbers(pad.Id)} {(connected ? "connected" : "disconnected")}");
            if (Clock.Ms - _started < 3000) return;
            var unsure = connected && pad is HidPad generic && Settings.PadMapFor(generic.Key) == null;
            Notify(Symbols.Game, pad.Name + (!connected ? " disconnected" : unsure ? " connected. If its buttons do the wrong thing, set them up in Settings, Controller" : " connected"));
            if (connected && Settings.OpenOnConnect && _mode != PadMode.Game) ShowHome();
        }

        // ---- Opening and closing games and apps ------------------------------------------------------------------

        readonly DispatcherTimer _launchWatch;
        readonly HashSet<IntPtr> _launchSeen = new();
        LaunchOverlay _launchScreen;
        LibraryItem _launchItem;
        long _launchedAt;
        bool _launchChecking;

        PadMode? RuleFor(string path, IntPtr window)
        {
            var item = Library.Find(path, WindowManager.Aumid(window));
            if (item?.Kind == ItemKind.Game)
            {
                _lastGame = item.Id;
                Interlocked.Exchange(ref _lastGameSeen, Clock.Ms);
            }
            return LibraryService.RuleFor(item) ?? Settings.ModeFor(path) switch { "Game" => PadMode.Game, "Desktop" => PadMode.Desktop, _ => null };
        }

        public void Open(LibraryItem item)
        {
            if (_launchScreen != null) return;
            var window = Library.FindWindow(item);
            if (window != null) { WindowManager.Focus(window.Handle); return; }

            _launchItem = item;
            _launchedAt = Clock.Ms;
            _launchSeen.Clear();
            _launchScreen = new LaunchOverlay(this, item);
            Home.OpenModal(_launchScreen);
            _launchWatch.Start();
            Task.Run(() =>
            {
                if (Library.Launch(item)) return;
                Ui(() =>
                {
                    EndLaunchScreen();
                    _launchItem = null;
                    Home.OpenModal(new ConfirmDialog(this, item.Name + " did not start", "Windows could not open it. It may have been moved or uninstalled. Scan again in Settings, under Library, to update the list.", "OK", null, null));
                });
            });
        }

        void EndLaunchScreen()
        {
            var screen = _launchScreen;
            _launchScreen = null;
            if (screen != null) Home.CloseModal(screen, true);
        }

        /// <summary>
        /// Games started through a store often open behind PadLounge, because Windows only lets the program in front hand over focus.
        /// This brings each new window of the game forward once, and stops as soon as you come back to PadLounge yourself.
        /// </summary>
        void WatchLaunch()
        {
            var item = _launchItem;
            if (_launchScreen != null && Home.Modal != _launchScreen) _launchScreen = null;     // hidden with B, or timed out
            if (item == null || Clock.Ms - _launchedAt > 90000) { _launchWatch.Stop(); _launchItem = null; EndLaunchScreen(); return; }
            if (_launchScreen != null && WindowManager.Front != Home.Handle) EndLaunchScreen();
            if (_launchChecking) return;
            _launchChecking = true;
            Task.Run(() =>
            {
                List<IntPtr> windows;
                try { windows = WindowsOf(item).Select(w => w.Handle).ToList(); }
                catch (Exception ex) { Log.Error("Launch watch", ex); windows = new List<IntPtr>(); }
                Ui(() =>
                {
                    _launchChecking = false;
                    if (_launchItem != item) return;
                    var fresh = windows.FirstOrDefault(h => !_launchSeen.Contains(h));
                    foreach (var h in windows) _launchSeen.Add(h);
                    if (fresh != IntPtr.Zero && WindowManager.Front == Home.Handle) WindowManager.Focus(fresh);
                });
            });
        }

        List<AppWindow> WindowsOf(LibraryItem item) => WindowManager.List().Where(w => Library.Find(w.ProcessPath, w.Aumid)?.Id == item.Id).ToList();

        void OnRunning(LibraryItem item, bool running)
        {
            _refresh.Start();
            if (running || !Settings.ReturnAfterGame || !Input.AnyConnected || item.Id != _lastGame) return;
            // Only when the game was in front a moment ago, not when it was closed from somewhere else.
            if (Clock.Ms - Interlocked.Read(ref _lastGameSeen) < 15000 && _launchItem?.Id != item.Id) ShowHome();
        }

        public void CloseItem(LibraryItem item) => CloseThenCheck(item.Name, WindowsOf(item), () => Kill(p => Library.Find(p)?.Id == item.Id));

        public void CloseWindow(AppWindow window) => CloseThenCheck(window.Title, new List<AppWindow> { window }, () => ForceClose(window));

        void CloseThenCheck(string name, List<AppWindow> windows, Action force)
        {
            foreach (var w in windows) WindowManager.Close(w.Handle);
            var deadline = Clock.Ms + 5000;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            timer.Tick += (_, _) =>
            {
                var left = windows.Where(w => Native.IsWindow(w.Handle) && Native.IsWindowVisible(w.Handle)).ToList();
                if (left.Count > 0 && Clock.Ms < deadline) return;
                timer.Stop();
                if (left.Count == 0 || Exiting || WindowManager.Front != Home.Handle) return;
                Home.OpenModal(new ConfirmDialog(this, name + " is still open", "It may be asking you to save, or it may have stopped responding. Force closing it loses anything you have not saved.",
                    "Force close", force, "Show it", () => WindowManager.Focus(left[0].Handle)));
            };
            timer.Start();
        }

        public void ForceClose(AppWindow window)
        {
            if (TestGuard.Blocks(window.Handle)) return;
            // Many apps share these two programs, so ending them would take everything else down too.
            var exe = System.IO.Path.GetFileName(window.ProcessPath ?? "");
            if (exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) { WindowManager.Close(window.Handle); return; }
            Task.Run(() =>
            {
                try { using var p = Process.GetProcessById((int)window.ProcessId); End(p); }
                catch (ArgumentException) { }
            });
        }

        void Kill(Func<string, bool> matches) => Task.Run(() =>
        {
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    var path = WindowManager.ProcessPath((uint)p.Id);
                    if (path.Length > 0 && matches(path) && (!TestGuard.Active || path.EndsWith("\\PadLounge.Tests.exe", StringComparison.OrdinalIgnoreCase))) End(p);
                }
        });

        static void End(Process p)
        {
            try { p.Kill(); Log.Info("Force closed process " + p.Id); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { Log.Error("Force close", ex); }
        }

        // ---- For the simulated controller ------------------------------------------------------------------------

        public Dictionary<string, object> DescribeState() => new()
        {
            ["mode"] = _mode.ToString(),
            ["front"] = WindowManager.Title(WindowManager.Front),
            ["page"] = Home.Page?.GetType().Name,
            ["modal"] = Home.Modal?.GetType().Name,
            ["focused"] = Home.Front?.Focused,
            ["homeActive"] = WindowManager.Front == Home.Handle,
            ["center"] = _center.IsOpen ? _center.Focused : null,
            ["switcher"] = _switcher.IsOpen ? _switcher.Focused : null,
            ["keyboard"] = _keyboard.IsOpen ? _keyboard.Focused : null,
            ["windowLayer"] = _hud.IsOpen,
            ["toast"] = _toast.Message,
            ["brightness"] = Brightness,
            ["scanning"] = Library.Scanning,
        };

        public Window VisibleWindow => _switcher.IsOpen ? _switcher : _center.IsOpen ? _center : _keyboard.IsOpen ? _keyboard : _hud.IsOpen ? _hud : _toast.IsOpen && WindowManager.Front != Home.Handle ? _toast : Home;
    }
}
