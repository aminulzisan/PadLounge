using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using PadLounge.Core;

namespace PadLounge.Input
{
    /// <summary>Polls every controller on its own thread and reports one merged stream of events.</summary>
    internal sealed class InputService : IDisposable
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

        readonly Settings _settings;
        readonly List<IPad> _pads = new();
        readonly Dictionary<string, PadTracker> _trackers = new();
        readonly HashSet<string> _known = new();
        readonly ConcurrentQueue<IPad> _added = new();
        readonly Thread _thread;
        volatile bool _running = true;
        bool _fastTimer;
        readonly PadScanner _scanner = new();
        readonly bool _simulated;
        long _nextScan, _rumbleUntil, _nextAwake;
        IPad _active, _rumbling;

        /// <summary>Raised on the polling thread, once per poll while a controller is connected.</summary>
        public event Action<PadFrame> Frame;
        public event Action<IPad, bool> ConnectionChanged;
        public event Action ActivePadChanged;

        /// <summary>Set while a game has the controller: PadLounge then only watches for the Guide button.</summary>
        public volatile bool LowPower;

        public InputService(Settings settings, IPad simulated)
        {
            _settings = settings;
            // A test run leaves real controllers alone, so using one does not disturb the test.
            _simulated = simulated != null;
            if (_simulated) _pads.Add(simulated);
            else for (uint i = 0; i < 4; i++) _pads.Add(new XInputPad(i));
            _thread = new Thread(Run) { IsBackground = true, Name = "Controller input", Priority = ThreadPriority.AboveNormal };
        }

        public IPad Active => _active;
        public bool AnyConnected => _active != null;
        public PadState LastState { get; private set; }
        /// <summary>A connected gamepad whose buttons can be set up by hand, if there is one.</summary>
        public HidPad Adjustable { get; private set; }

        public void Start() => _thread.Start();

        /// <summary>Adds a gamepad that is not a real device, for tests.</summary>
        public void Add(IPad pad) => _added.Enqueue(pad);

        public void Pulse(float strength, int ms)
        {
            var pad = _active;
            if (!_settings.Vibration || pad == null) return;
            pad.Rumble(strength, strength * 0.6f);
            _rumbling = pad;
            Interlocked.Exchange(ref _rumbleUntil, Clock.Ms + ms);
        }

        void Run()
        {
            var last = Clock.Ms;
            while (_running)
            {
                try
                {
                    var now = Clock.Ms;
                    var dt = MathX.Clamp((now - last) / 1000f, 0.001f, 0.05f);
                    last = now;
                    Poll(now, dt);
                }
                catch (Exception ex) { Log.Error("Controller poll", ex); Thread.Sleep(250); }

                var wantFast = _active != null && !LowPower;
                if (wantFast != _fastTimer)
                {
                    if (wantFast) timeBeginPeriod(1); else timeEndPeriod(1);
                    _fastTimer = wantFast;
                }
                Thread.Sleep(_active == null ? 100 : LowPower ? 30 : 7);
            }
            if (_fastTimer) timeEndPeriod(1);
        }

        void Poll(long now, float dt)
        {
            if (now >= _nextScan && !_simulated)
            {
                _nextScan = now + 3000;
                if (_settings.ReadDirectly) _pads.AddRange(_scanner.FindNew(new HashSet<string>(_pads.Select(p => p.Id)), _settings.PadMapFor));
                else foreach (var pad in _pads.OfType<HidDevicePad>()) pad.Close();
            }
            while (_added.TryDequeue(out var extra)) _pads.Add(extra);

            var frame = new PadFrame { Now = now, Dt = dt };
            PadState activeState = default;
            var activeSeen = false;

            for (int i = _pads.Count - 1; i >= 0; i--)
            {
                var pad = _pads[i];
                var ok = pad.TryRead(out var state);
                if (!_trackers.TryGetValue(pad.Id, out var tracker)) _trackers[pad.Id] = tracker = new PadTracker();
                tracker.ChordEnabled = _settings.GuideChord;

                if (!ok)
                {
                    if (pad.Connected) continue;
                    if (_known.Remove(pad.Id))
                    {
                        tracker.Reset(frame.Events);
                        if (_active == pad) { _active = null; ActivePadChanged?.Invoke(); }
                        if (Adjustable == pad) Adjustable = _pads.OfType<HidPad>().FirstOrDefault(p => p != pad && _known.Contains(p.Id));
                        ConnectionChanged?.Invoke(pad, false);
                    }
                    if (pad is HidDevicePad) { _pads.RemoveAt(i); _trackers.Remove(pad.Id); }
                    continue;
                }

                if (_known.Add(pad.Id))
                {
                    if (pad is HidPad generic) Adjustable = generic;
                    ConnectionChanged?.Invoke(pad, true);
                }
                if (_active == null || (pad != _active && state.IsActive && !LastState.IsActive))
                {
                    _active = pad;
                    ActivePadChanged?.Invoke();
                }
                tracker.Update(state, now, frame.Events);
                if (pad == _active) { activeState = state; activeSeen = true; }
            }

            if (_rumbling != null && now >= Interlocked.Read(ref _rumbleUntil)) { _rumbling.Rumble(0, 0); _rumbling = null; }

            if (activeSeen)
            {
                LastState = activeState;
                frame.State = activeState;
                if (activeState.IsActive && now >= _nextAwake)
                {
                    // Windows does not count controller input as activity, so tell it the screen is in use.
                    _nextAwake = now + 20000;
                    SetThreadExecutionState(0x00000003);
                }
            }
            if (activeSeen || frame.Events.Count > 0) Frame?.Invoke(frame);
        }

        public void Dispose()
        {
            _running = false;
            if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join(500);
            _rumbling?.Rumble(0, 0);
        }
    }
}
