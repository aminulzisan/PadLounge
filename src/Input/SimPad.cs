using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using PadLounge.Core;

namespace PadLounge.Input
{
    /// <summary>
    /// A controller that takes its input from a named pipe, for trying PadLounge without hardware. Only used with --sim.
    /// One command per line, one answer per line:
    ///   press A [ms] | down A | up A | stick L|R x y | trigger L|R value | release | family xbox|ps | connect | disconnect
    ///   state | shot file.png
    /// </summary>
    internal sealed class SimPad : IPad
    {
        public const string PipeName = "PadLoungeSim";
        readonly object _gate = new();
        PadState _state = new() { Battery = 80 };
        PadButton _held;
        volatile bool _connected = true;

        /// <summary>Answers "state" and "shot", which need the user interface.</summary>
        public Func<string, string, string> Query;

        public string Id => "sim";
        public string Name => "Simulated controller";
        public PadFamily Family { get; private set; } = PadFamily.Xbox;
        public bool Connected => _connected;

        public bool TryRead(out PadState state)
        {
            lock (_gate)
            {
                state = _state;
                state.Buttons = _held;
                return _connected;
            }
        }

        public void Rumble(float low, float high) { }

        public void Listen() => new Thread(Serve) { IsBackground = true, Name = "Simulated controller" }.Start();

        void Serve()
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1);
                    pipe.WaitForConnection();
                    var reader = new StreamReader(pipe);
                    var writer = new StreamWriter(pipe) { AutoFlush = true };
                    while (reader.ReadLine() is { } line)
                    {
                        string answer;
                        try { answer = Handle(line.Trim()); }
                        catch (Exception ex) when (ex is ArgumentException || ex is FormatException || ex is IndexOutOfRangeException) { answer = "error: " + ex.Message; }
                        writer.WriteLine(answer);
                    }
                }
                catch (IOException) { }
                catch (Exception ex) { Log.Error("Simulated controller", ex); Thread.Sleep(200); }
            }
        }

        string Handle(string line)
        {
            var p = line.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 0) return "ok";
            var rest = p.Length > 1 ? p[1].Trim() : "";
            var a = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            switch (p[0])
            {
                case "press":
                    var buttons = Parse(a[0]);
                    Hold(buttons, true);
                    Thread.Sleep(a.Length > 1 ? int.Parse(a[1]) : 60);
                    Hold(buttons, false);
                    Thread.Sleep(45);
                    return "ok";
                case "down": Hold(Parse(a[0]), true); return "ok";
                case "up": Hold(Parse(a[0]), false); return "ok";
                case "stick":
                    lock (_gate)
                        if (a[0] == "L") { _state.LX = Number(a[1]); _state.LY = Number(a[2]); }
                        else { _state.RX = Number(a[1]); _state.RY = Number(a[2]); }
                    return "ok";
                case "trigger": lock (_gate) if (a[0] == "L") _state.L2 = Number(a[1]); else _state.R2 = Number(a[1]); return "ok";
                case "release": lock (_gate) { _state = new PadState { Battery = 80 }; _held = 0; } return "ok";
                case "family": Family = a[0] == "ps" ? PadFamily.PlayStation : PadFamily.Xbox; return "ok";
                case "connect": _connected = true; return "ok";
                case "disconnect": _connected = false; return "ok";
                default: return Query?.Invoke(p[0], rest) ?? "unknown command";
            }
        }

        void Hold(PadButton b, bool down)
        {
            lock (_gate)
            {
                _held = down ? _held | b : _held & ~b;
                // Triggers are analog on a real controller.
                if ((b & PadButton.L2) != 0) { _held &= ~PadButton.L2; _state.L2 = down ? 1 : 0; }
                if ((b & PadButton.R2) != 0) { _held &= ~PadButton.R2; _state.R2 = down ? 1 : 0; }
            }
        }

        static PadButton Parse(string names) => names.Split('+').Aggregate(PadButton.None, (all, n) => all | (PadButton)Enum.Parse(typeof(PadButton), Short(n), true));
        static string Short(string n) => n switch { "LB" => "L1", "RB" => "R1", "LT" => "L2", "RT" => "R2", _ => n };
        static float Number(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    }
}
