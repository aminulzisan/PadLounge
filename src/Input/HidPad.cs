using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PadLounge.Core;
using Microsoft.Win32.SafeHandles;

namespace PadLounge.Input
{
    /// <summary>The orders in which gamepads commonly number their buttons.</summary>
    internal enum PadLayout { Classic, Mobile, MobileSwapped, Twin, Adapter, Numbered }

    internal enum HidAxis { X, Y, Z, Rx, Ry, Rz, Slider, Accelerator, Brake }

    /// <summary>One reading of a gamepad in its own terms, before anything decides what the buttons mean.</summary>
    internal sealed class HidReading
    {
        public const int AxisCount = 9;
        public const int HatUp = 1, HatRight = 2, HatDown = 4, HatLeft = 8;

        /// <summary>Bit 0 is the first button.</summary>
        public ulong Buttons;
        /// <summary>The directions held on the D-pad.</summary>
        public int Hat;
        /// <summary>From 0 to 1, or NaN for an axis the gamepad does not have.</summary>
        public readonly float[] Axes = Enumerable.Repeat(float.NaN, AxisCount).ToArray();

        public float this[HidAxis a] { get => Axes[(int)a]; set => Axes[(int)a] = value; }
        public bool Has(HidAxis a) => !float.IsNaN(this[a]);
        /// <summary>True for an axis that rests at its lowest value, like a trigger.</summary>
        public bool AtMinimum(HidAxis a) => this[a] < 0.1f;

        public HidReading Copy()
        {
            var next = new HidReading { Buttons = Buttons, Hat = Hat };
            Axes.CopyTo(next.Axes, 0);
            return next;
        }

        /// <summary>Turns a clockwise position, with 0 for up and 7 for up and left, into the directions held.</summary>
        public static int HatFrom(int position) => position switch
        {
            0 => HatUp, 1 => HatUp | HatRight, 2 => HatRight, 3 => HatRight | HatDown,
            4 => HatDown, 5 => HatDown | HatLeft, 6 => HatLeft, 7 => HatLeft | HatUp, _ => 0,
        };
    }

    /// <summary>
    /// Says which part of a gamepad plays which role. Written as "A=b1;LX=+X;L2=b6|Rx": b is a button, h a D-pad direction,
    /// a plain name a whole axis, and a sign one direction of it. A bar separates alternatives.
    /// </summary>
    internal sealed class PadMap
    {
        enum Kind { Button, Hat, Whole, Inverted, Plus, Minus }

        readonly struct Source
        {
            public readonly Kind Kind;
            public readonly int Index;
            public Source(Kind kind, int index) { Kind = kind; Index = index; }

            public static bool TryParse(string text, out Source source)
            {
                source = default;
                if (text.Length < 1) return false;
                var rest = text.Substring(1);
                if ((text[0] == 'b' || text[0] == 'h') && int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                {
                    if (text[0] == 'b' ? n > 63 : n is not (1 or 2 or 4 or 8)) return false;
                    source = new Source(text[0] == 'b' ? Kind.Button : Kind.Hat, n);
                    return true;
                }
                var kind = text[0] switch { '+' => Kind.Plus, '-' => Kind.Minus, '~' => Kind.Inverted, _ => Kind.Whole };
                var at = Array.IndexOf(Enum.GetNames(typeof(HidAxis)), kind == Kind.Whole ? text : rest);
                if (at < 0) return false;
                source = new Source(kind, at);
                return true;
            }

            /// <summary>How far this is pressed, from 0 to 1.</summary>
            public float Pressed(HidReading r)
            {
                if (Kind == Kind.Button) return (r.Buttons >> Index & 1) != 0 ? 1 : 0;
                if (Kind == Kind.Hat) return (r.Hat & Index) != 0 ? 1 : 0;
                var v = r.Axes[Index];
                if (float.IsNaN(v)) return 0;
                return MathX.Clamp(Kind switch { Kind.Whole => v, Kind.Inverted => 1 - v, Kind.Plus => v * 2 - 1, _ => 1 - v * 2 }, 0f, 1f);
            }

            /// <summary>A stick axis from -1 to 1, with the direction this names as positive.</summary>
            public float Swing(HidReading r, int centred)
            {
                if (Kind is not (Kind.Plus or Kind.Minus) || (centred & 1 << Index) == 0 || float.IsNaN(r.Axes[Index])) return 0;
                var v = r.Axes[Index] * 2 - 1;
                return Kind == Kind.Plus ? v : -v;
            }
        }

        public static readonly PadButton[] Buttons =
        {
            PadButton.A, PadButton.B, PadButton.X, PadButton.Y, PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right, PadButton.L1, PadButton.R1,
            PadButton.L2, PadButton.R2, PadButton.View, PadButton.Menu, PadButton.L3, PadButton.R3, PadButton.Guide, PadButton.Touch,
        };
        static readonly string[] Swings = { "LX", "LY", "RX", "RY" };

        readonly Dictionary<PadButton, Source[]> _buttons = new();
        readonly Source[][] _swings = { new Source[0], new Source[0], new Source[0], new Source[0] };

        public string Text { get; private set; }

        /// <summary>Returns null when the text is not a usable map. A map needs at least a button that confirms.</summary>
        public static PadMap Parse(string text)
        {
            var map = new PadMap { Text = text };
            foreach (var part in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var at = part.IndexOf('=');
                if (at < 1) return null;
                var sources = new List<Source>();
                foreach (var s in part.Substring(at + 1).Split('|'))
                {
                    if (!Source.TryParse(s, out var source)) return null;
                    sources.Add(source);
                }
                var name = part.Substring(0, at);
                var swing = Array.IndexOf(Swings, name);
                if (swing >= 0) map._swings[swing] = sources.ToArray();
                else if (char.IsLetter(name[0]) && Enum.TryParse(name, false, out PadButton b) && Array.IndexOf(Buttons, b) >= 0) map._buttons[b] = sources.ToArray();
                else return null;
            }
            return map._buttons.ContainsKey(PadButton.A) ? map : null;
        }

        /// <summary>The usual map for a layout, using a reading taken at rest to tell sticks from triggers.</summary>
        public static PadMap For(PadLayout layout, HidReading rest)
        {
            var mobile = layout is PadLayout.Mobile or PadLayout.MobileSwapped;
            var face = layout switch
            {
                PadLayout.Mobile => "A=b0;B=b1;X=b3;Y=b4",
                PadLayout.MobileSwapped => "A=b1;B=b0;X=b4;Y=b3",
                PadLayout.Twin or PadLayout.Adapter => "A=b2;B=b1;X=b3;Y=b0",
                PadLayout.Numbered => "A=b0;B=b1;X=b2;Y=b3",
                _ => "A=b1;B=b2;X=b0;Y=b3",
            };
            var others = mobile ? "L1=b6;R1=b7;View=b10;Menu=b11;Guide=b12;L3=b13;R3=b14"
                : (layout == PadLayout.Adapter ? "L1=b6;R1=b7" : "L1=b4;R1=b5") + ";View=b8;Menu=b9;L3=b10;R3=b11;Guide=b12;Touch=b13";
            var (l2, r2) = mobile ? ("b8", "b9") : layout == PadLayout.Adapter ? ("b4", "b5") : ("b6", "b7");

            bool Both(HidAxis a, HidAxis b) => rest.Has(a) && rest.Has(b);
            bool Triggers(HidAxis a, HidAxis b) => Both(a, b) && rest.AtMinimum(a) && rest.AtMinimum(b);
            var stick = "";
            if (Both(HidAxis.Rx, HidAxis.Ry) && (!Both(HidAxis.Z, HidAxis.Rz) || Triggers(HidAxis.Z, HidAxis.Rz)))
            {
                stick = ";RX=+Rx;RY=-Ry";
                if (Triggers(HidAxis.Z, HidAxis.Rz)) { l2 += "|Z"; r2 += "|Rz"; }
            }
            else if (Both(HidAxis.Z, HidAxis.Rz))
            {
                stick = layout == PadLayout.Adapter ? ";RX=+Rz;RY=-Z" : ";RX=+Z;RY=-Rz";
                if (Triggers(HidAxis.Rx, HidAxis.Ry)) { l2 += "|Rx"; r2 += "|Ry"; }
            }
            if (rest.Has(HidAxis.Brake)) l2 += "|Brake";
            if (rest.Has(HidAxis.Accelerator)) r2 += "|Accelerator";
            return Parse($"{face};Up=h1;Right=h2;Down=h4;Left=h8;{others};L2={l2};R2={r2};LX=+X;LY=-Y{stick}");
        }

        /// <param name="centred">Which axes have been seen near their middle. The others are not trusted as sticks.</param>
        public PadState Apply(HidReading r, int centred)
        {
            var s = new PadState { Battery = -1 };
            foreach (var pair in _buttons)
            {
                var pressed = 0f;
                foreach (var source in pair.Value) pressed = Math.Max(pressed, source.Pressed(r));
                if (pair.Key == PadButton.L2) s.L2 = pressed;
                else if (pair.Key == PadButton.R2) s.R2 = pressed;
                else if (pressed > 0.5f) s.Buttons |= pair.Key;
            }
            float Swing(int i) => _swings[i].Length > 0 ? _swings[i][0].Swing(r, centred) : 0;
            s.LX = Swing(0); s.LY = Swing(1); s.RX = Swing(2); s.RY = Swing(3);
            return s;
        }
    }

    /// <summary>Finds which part of a gamepad moved, for the setup screen.</summary>
    internal static class PadLearner
    {
        /// <summary>The button, direction or axis that is pressed now and was not at rest, in the words of <see cref="PadMap"/>. Null when nothing is.</summary>
        public static string Pressed(HidReading rest, HidReading now, bool stick)
        {
            if (!stick)
            {
                var fresh = now.Buttons & ~rest.Buttons;
                for (int i = 0; i < 64; i++) if ((fresh >> i & 1) != 0) return "b" + i;
                var hat = now.Hat & ~rest.Hat;
                if (hat is 1 or 2 or 4 or 8) return "h" + hat;
            }
            string best = null;
            var most = 0.35f;
            for (int i = 0; i < HidReading.AxisCount; i++)
            {
                var move = now.Axes[i] - rest.Axes[i];
                if (float.IsNaN(move) || Math.Abs(move) <= most) continue;
                var name = ((HidAxis)i).ToString();
                if (rest.Axes[i] > 0.25f && rest.Axes[i] < 0.75f) best = (move > 0 ? "+" : "-") + name;
                else if (!stick) best = move > 0 ? name : "~" + name;
                else continue;
                most = Math.Abs(move);
            }
            return best;
        }

        public static bool IsAtRest(HidReading rest, HidReading now)
        {
            if ((now.Buttons & ~rest.Buttons) != 0 || (now.Hat & ~rest.Hat) != 0) return false;
            for (int i = 0; i < HidReading.AxisCount; i++) if (Math.Abs(now.Axes[i] - rest.Axes[i]) > 0.2f) return false;
            return true;
        }
    }

    /// <summary>Uses the description a gamepad gives of itself to read its reports.</summary>
    internal sealed class HidLayout : IDisposable
    {
        public const int Success = 0x00110000;
        const int CapsSize = 72;
        const ushort Desktop = 1, Simulation = 2, ButtonPage = 9, HatSwitch = 0x39;

        struct Value { public ushort Page, Usage; public int Axis, Bits, Min, Max; }

        readonly IntPtr _data;
        readonly bool _owned;
        readonly List<Value> _values = new();
        readonly ushort[] _pressed = new ushort[256];

        /// <param name="owned">Whether to give the description back to Windows when done.</param>
        public HidLayout(IntPtr data, Hid.Caps caps, bool owned)
        {
            _data = data;
            _owned = owned;
            var count = caps.InputButtonCaps;
            var raw = new byte[Math.Max(1, (int)count) * CapsSize];
            if (count > 0 && Hid.HidP_GetButtonCaps(0, raw, ref count, data) == Success)
                for (int at = 0; at < count * CapsSize; at += CapsSize)
                    if (Word(raw, at) == ButtonPage) ButtonCount = Math.Max(ButtonCount, Word(raw, at + (raw[at + 12] != 0 ? 58 : 56)));

            count = caps.InputValueCaps;
            raw = new byte[Math.Max(1, (int)count) * CapsSize];
            if (count > 0 && Hid.HidP_GetValueCaps(0, raw, ref count, data) == Success)
                for (int at = 0; at < count * CapsSize; at += CapsSize)
                {
                    ushort first = Word(raw, at + 56), last = raw[at + 12] != 0 ? Word(raw, at + 58) : first;
                    for (int usage = first; usage <= last && usage - first < 16; usage++) Add(Word(raw, at), (ushort)usage, raw, at);
                }
        }

        void Add(ushort page, ushort usage, byte[] raw, int at)
        {
            var axis = page switch
            {
                Desktop when usage is >= 0x30 and <= 0x36 => usage - 0x30,
                Desktop when usage == HatSwitch => -1,
                Simulation when usage == 0xC4 => (int)HidAxis.Accelerator,
                Simulation when usage == 0xC5 => (int)HidAxis.Brake,
                _ => -2,
            };
            if (axis == -2 || _values.Any(v => v.Page == page && v.Usage == usage)) return;
            var value = new Value { Page = page, Usage = usage, Axis = axis, Bits = Word(raw, at + 18), Min = BitConverter.ToInt32(raw, at + 40), Max = BitConverter.ToInt32(raw, at + 44) };
            // Some descriptions give a top value that only makes sense as an unsigned number.
            if (value.Max <= value.Min) { value.Min = 0; value.Max = value.Bits >= 31 ? int.MaxValue : (1 << value.Bits) - 1; }
            _values.Add(value);
        }

        static ushort Word(byte[] b, int at) => BitConverter.ToUInt16(b, at);

        public int ButtonCount { get; }
        public bool HasHat => _values.Any(v => v.Axis == -1);
        public bool Has(HidAxis axis) => _values.Any(v => v.Axis == (int)axis);
        public bool HasPedals => Has(HidAxis.Accelerator) || Has(HidAxis.Brake);

        /// <summary>Tells gamepads from flight sticks, wheels and other things that share the same device type.</summary>
        public bool LooksLikeGamepad(Hid.Caps caps, ushort vendor)
        {
            if (!Has(HidAxis.X) || !Has(HidAxis.Y) || ButtonCount < 4) return false;
            if (caps.IsGamepad) return true;
            var plainAdapter = vendor is 0x0079 or 0x0810;
            return caps.IsJoystick && ButtonCount is >= 8 and <= 16 && (HasHat || plainAdapter) && !Has(HidAxis.Slider) && !HasPedals;
        }

        /// <summary>Returns the new reading. Parts that this report does not carry keep their last value.</summary>
        public HidReading Read(byte[] report, HidReading last)
        {
            var next = last.Copy();
            var count = (uint)_pressed.Length;
            if (Hid.HidP_GetUsages(0, ButtonPage, 0, _pressed, ref count, _data, report, (uint)report.Length) == Success)
            {
                next.Buttons = 0;
                for (int i = 0; i < count; i++) if (_pressed[i] is >= 1 and <= 64) next.Buttons |= 1UL << (_pressed[i] - 1);
            }
            foreach (var v in _values)
            {
                if (Hid.HidP_GetUsageValue(0, v.Page, 0, v.Usage, out var raw, _data, report, (uint)report.Length) != Success) continue;
                var value = Scale(raw, v.Bits, v.Min, v.Max, out var inside);
                if (v.Axis >= 0) next.Axes[v.Axis] = value;
                else next.Hat = inside ? HidReading.HatFrom(((int)Signed(raw, v.Bits, v.Min) - v.Min) * (v.Max - v.Min == 3 ? 2 : 1)) : 0;
            }
            return next;
        }

        static long Signed(uint raw, int bits, int min) => min < 0 && bits < 32 && (raw >> (bits - 1) & 1) != 0 ? raw - (1L << bits) : min < 0 ? (int)raw : raw;

        internal static float Scale(uint raw, int bits, int min, int max, out bool inside)
        {
            var v = Signed(raw, bits, min);
            inside = v >= min && v <= max;
            return MathX.Clamp((float)((v - (double)min) / ((double)max - min)), 0f, 1f);
        }

        public void Dispose() { if (_owned) Hid.HidD_FreePreparsedData(_data); }
    }

    /// <summary>Any other gamepad. Most number their buttons in one of a few ways, and the setup screen covers the rest.</summary>
    internal sealed class HidPad : HidDevicePad
    {
        readonly HidLayout _layout;
        readonly PadLayout _usual;
        readonly object _gate = new();
        PadMap _map;
        HidReading _reading = new();
        HidReading _rest;
        PadState _latest;
        int _centred;
        bool _awake, _quiet;

        public HidPad(string path, SafeFileHandle handle, int reportLength, HidLayout layout, PadLayout usual, string name, string key, string savedMap)
            : base(path, handle, reportLength)
        {
            _layout = layout;
            _usual = usual;
            Name = name;
            Key = key;
            _map = PadMap.Parse(savedMap);
        }

        /// <summary>Names the model, so a map made for one gamepad is used for all like it.</summary>
        public string Key { get; }
        public override PadFamily Family => PadFamily.Xbox;
        /// <summary>While set, the gamepad looks untouched to the rest of the app.</summary>
        public volatile bool Learning;
        readonly List<(HidReading Reading, long At)> _heard = new();

        /// <summary>Everything the gamepad said since the last call while <see cref="Learning"/>, so a short press is not lost when the screen is busy.</summary>
        public List<(HidReading Reading, long At)> TakeReadings()
        {
            lock (_gate) { var all = _heard.ToList(); _heard.Clear(); if (all.Count == 0) all.Add((_reading, Clock.Ms)); return all; }
        }

        /// <summary>Null goes back to the usual map for this kind of gamepad.</summary>
        public void UseMap(string text)
        {
            lock (_gate) _map = PadMap.Parse(text) ?? PadMap.For(_usual, _rest ?? _reading);
        }

        protected override void Report(byte[] buffer, int length) => Accept(_layout.Read(buffer, _reading));

        internal void Accept(HidReading r)
        {
            lock (_gate)
            {
                _reading = r;
                if (Learning && _heard.Count < 2000) _heard.Add((r, Clock.Ms)); else if (!Learning) _heard.Clear();
                for (int i = 0; i < HidReading.AxisCount; i++) if (Math.Abs(r.Axes[i] * 2 - 1) < 0.4f) _centred |= 1 << i;
                if (!_awake)
                {
                    // Keyboards and other gadgets can also claim to be gamepads. A button press proves that this one is.
                    var pressed = 0;
                    for (var b = r.Buttons; b != 0; b &= b - 1) pressed++;
                    if (pressed == 0 && r.Hat == 0) _rest = r;
                    if (pressed == 0 && r.Hat == 0 || pressed > 3) return;
                    _awake = true;
                    _map ??= PadMap.For(_usual, _rest ?? r);
                }
                _latest = _map.Apply(r, _centred);
            }
        }

        public override bool TryRead(out PadState state)
        {
            lock (_gate)
            {
                // What is still held when the setup screen closes must not count as a new press.
                if (Learning) _quiet = true;
                else if (_quiet && _latest.Buttons == PadButton.None) _quiet = false;
                state = _quiet ? new PadState { Battery = -1 } : _latest;
            }
            return Connected && _awake;
        }

        protected override void Closed() => _layout?.Dispose();
    }

    /// <summary>Looks for controllers that Windows does not already offer as Xbox controllers.</summary>
    internal sealed class PadScanner
    {
        readonly HashSet<string> _notPads = new();

        /// <param name="open">Devices that are already being read.</param>
        /// <param name="savedMap">Gives the button map the user made for a model, if any.</param>
        public List<HidDevicePad> FindNew(ICollection<string> open, Func<string, string> savedMap)
        {
            var found = new List<HidDevicePad>();
            var present = Hid.DevicePaths();
            _notPads.IntersectWith(present);
            foreach (var path in present)
            {
                if (open.Contains(path) || _notPads.Contains(path)) continue;
                // A device that is busy is tried again at the next scan. One that is no gamepad is left alone until it is plugged in again.
                if (!Inspect(path, savedMap, out var pad)) _notPads.Add(path);
                if (pad == null) continue;
                pad.Start();
                found.Add(pad);
            }
            return found;
        }

        static bool Inspect(string path, Func<string, string> savedMap, out HidDevicePad pad)
        {
            pad = null;
            // Windows marks the HID side of Xbox controllers this way. Those are read through XInput.
            if (path.IndexOf("ig_", StringComparison.OrdinalIgnoreCase) >= 0) return false;

            Hid.Attributes id;
            Hid.Caps caps;
            using (var look = Hid.Open(path, 0))
            {
                if (look == null || !Hid.TryDescribe(look, out id, out caps)) return look == null;
                if (!caps.IsGamepad && !caps.IsJoystick || caps.InputLength < 3 || PadModels.Ignored(id.Vendor, id.Product)) return false;
            }

            pad = SonyPad.TryOpen(path, id, caps, out var busy);
            if (pad != null || busy) return true;

            var handle = Hid.Open(path, Hid.Read);
            if (handle == null) return true;
            if (Hid.HidD_GetPreparsedData(handle, out var data))
            {
                var layout = new HidLayout(data, caps, true);
                if (layout.LooksLikeGamepad(caps, id.Vendor))
                {
                    var key = $"{id.Vendor:x4}:{id.Product:x4}";
                    pad = new HidPad(path, handle, caps.InputLength, layout, PadModels.Layout(id.Vendor, id.Product, layout.ButtonCount, layout.HasPedals),
                        PadModels.Name(id.Vendor, Hid.ProductName(handle), "Game controller"), key, savedMap(key));
                    return true;
                }
                layout.Dispose();
            }
            handle.Dispose();
            return false;
        }
    }
}
