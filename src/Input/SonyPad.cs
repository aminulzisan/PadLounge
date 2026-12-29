using System;
using System.Threading;
using PadLounge.Core;
using Microsoft.Win32.SafeHandles;

namespace PadLounge.Input
{
    /// <summary>Decodes DualSense and DualShock 4 input reports. Pure byte work, so it is unit tested.</summary>
    internal static class SonyReport
    {
        public static bool TryParse(byte[] r, int length, SonyKind kind, bool official, bool bluetooth, ref PadState s)
        {
            if (length < 10) return false;
            var dualSense = kind == SonyKind.DualSense;
            if (dualSense && r[0] == 0x31 && length >= 55) return DualSense(r, 2, official, ref s);
            if (dualSense && r[0] == 0x01 && !bluetooth && length >= 54) return DualSense(r, 1, official, ref s);
            if (!dualSense && r[0] == 0x11 && length >= 41) return DualShock(r, 3, true, official, ref s);
            // The short Bluetooth report has the same layout on both controllers.
            if (r[0] == 0x01) return DualShock(r, 1, !dualSense && !bluetooth && length >= 39, official, ref s);
            return false;
        }

        /// <summary>
        /// Controllers without a touchpad leave its bytes at zero, which reads as a finger that never lifts.
        /// So touches only count once the touchpad has reported that nothing touches it.
        /// </summary>
        public static void CheckTouch(ref PadState s, ref bool trusted)
        {
            if (!s.TouchActive) trusted = true;
            else if (!trusted) s.TouchActive = false;
        }

        static bool DualSense(byte[] r, int o, bool official, ref PadState s)
        {
            Sticks(r, o, ref s);
            s.L2 = r[o + 4] / 255f;
            s.R2 = r[o + 5] / 255f;
            s.Buttons = Buttons(r[o + 7], r[o + 8], r[o + 9]);
            // Controllers made by other companies keep the touchpad and battery in other places.
            Touch(r, o + (official ? 32 : 31), ref s);
            var power = r[o + (official ? 52 : 29)];
            if (!official && (power == 0 || (power & 0x0F) == 0x0C)) { s.Battery = -1; s.Charging = false; return true; }
            s.Battery = Math.Min(100, (power & 0x0F) * 10 + 5);
            s.Charging = (power >> 4) is 1 or 2;
            if ((power >> 4) == 2) s.Battery = 100;
            return true;
        }

        static bool DualShock(byte[] r, int o, bool full, bool official, ref PadState s)
        {
            Sticks(r, o, ref s);
            s.Buttons = Buttons(r[o + 4], r[o + 5], r[o + 6]);
            s.L2 = r[o + 7] / 255f;
            s.R2 = r[o + 8] / 255f;
            if (!full) { s.Battery = -1; s.TouchActive = false; return true; }
            Touch(r, o + 34, ref s);
            var power = r[o + 29];
            s.Charging = (power & 0x10) != 0;
            if (!official && (power & 0x0F) == 0) { s.Battery = -1; return true; }
            s.Battery = Math.Min(100, (power & 0x0F) * 100 / (s.Charging ? 11 : 8));
            return true;
        }

        static void Sticks(byte[] r, int o, ref PadState s)
        {
            s.LX = Axis(r[o]); s.LY = -Axis(r[o + 1]);
            s.RX = Axis(r[o + 2]); s.RY = -Axis(r[o + 3]);
        }

        static float Axis(byte v) => MathX.Clamp((v - 128) / 127f, -1f, 1f);

        static void Touch(byte[] r, int o, ref PadState s)
        {
            s.TouchActive = (r[o] & 0x80) == 0;
            s.TouchId = r[o] & 0x7F;
            s.TouchX = r[o + 1] | (r[o + 2] & 0x0F) << 8;
            s.TouchY = r[o + 2] >> 4 | r[o + 3] << 4;
        }

        static PadButton Buttons(byte face, byte shoulder, byte extra)
        {
            PadButton b = (face & 0x0F) switch
            {
                0 => PadButton.Up,
                1 => PadButton.Up | PadButton.Right,
                2 => PadButton.Right,
                3 => PadButton.Right | PadButton.Down,
                4 => PadButton.Down,
                5 => PadButton.Down | PadButton.Left,
                6 => PadButton.Left,
                7 => PadButton.Left | PadButton.Up,
                _ => PadButton.None,
            };
            if ((face & 0x10) != 0) b |= PadButton.X;       // square
            if ((face & 0x20) != 0) b |= PadButton.A;       // cross
            if ((face & 0x40) != 0) b |= PadButton.B;       // circle
            if ((face & 0x80) != 0) b |= PadButton.Y;       // triangle
            if ((shoulder & 0x01) != 0) b |= PadButton.L1;
            if ((shoulder & 0x02) != 0) b |= PadButton.R1;
            if ((shoulder & 0x10) != 0) b |= PadButton.View;
            if ((shoulder & 0x20) != 0) b |= PadButton.Menu;
            if ((shoulder & 0x40) != 0) b |= PadButton.L3;
            if ((shoulder & 0x80) != 0) b |= PadButton.R3;
            if ((extra & 0x01) != 0) b |= PadButton.Guide;
            if ((extra & 0x02) != 0) b |= PadButton.Touch;
            return b;
        }
    }

    /// <summary>Builds the reports that make PlayStation controllers vibrate.</summary>
    internal static class SonyRumble
    {
        /// <param name="low">The strong, slow motor on the left, from 0 to 1.</param>
        /// <param name="high">The light, fast motor on the right, from 0 to 1.</param>
        /// <param name="enable">Off hands the motors of a DualSense back to the sound-driven effects that games use.</param>
        public static byte[] Build(SonyKind kind, bool official, bool bluetooth, float low, float high, bool enable = true)
        {
            byte left = (byte)(MathX.Clamp(low, 0, 1) * 255), right = (byte)(MathX.Clamp(high, 0, 1) * 255);
            byte[] r;
            if (kind == SonyKind.DualSense)
            {
                r = new byte[bluetooth ? 78 : 48];
                var o = bluetooth ? 3 : 1;
                r[0] = (byte)(bluetooth ? 0x31 : 0x02);
                if (bluetooth) r[2] = 0x10;
                if (enable) r[o] = 0x03;
                // Half strength feels the same as full strength on an Xbox controller.
                r[o + 2] = (byte)(right >> 1);
                r[o + 3] = (byte)(left >> 1);
            }
            else
            {
                r = new byte[bluetooth ? 78 : 32];
                var o = bluetooth ? 6 : 4;
                r[0] = (byte)(bluetooth ? 0x11 : 0x05);
                if (bluetooth) { r[1] = 0xC4; r[3] = 0x01; }
                else r[1] = (byte)(official ? 0x01 : 0x07);
                r[o] = right;
                r[o + 1] = left;
                // Some other makes ignore a report that leaves out the light.
                if (!official) r[o + 4] = 0x40;
            }
            if (bluetooth) BitConverter.GetBytes(Checksum(r, r.Length - 4)).CopyTo(r, r.Length - 4);
            return r;
        }

        /// <summary>CRC-32 of the Bluetooth header byte followed by the report.</summary>
        internal static uint Checksum(byte[] r, int length)
        {
            var crc = Step(0xFFFFFFFF, 0xA2);
            for (int i = 0; i < length; i++) crc = Step(crc, r[i]);
            return ~crc;
        }

        static uint Step(uint crc, byte b)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            return crc;
        }
    }

    /// <summary>
    /// A DualSense, a DualShock 4, or a controller that another company made for the PS4 or PS5.
    /// Read straight from the HID interface, so no extra driver is needed.
    /// </summary>
    internal sealed class SonyPad : HidDevicePad
    {
        const byte CapabilitiesReport = 3, CanVibrate = 0x08;

        readonly SonyKind _kind;
        readonly bool _official, _bluetooth, _vibrates;
        readonly int _outputLength;
        readonly object _gate = new(), _writeGate = new();
        PadState _latest;
        bool _hasReading, _touchTrusted;

        SafeFileHandle _writer;
        float _low, _high;
        bool _writing, _changed, _closed;

        SonyPad(string path, SafeFileHandle handle, Hid.Attributes id, Hid.Caps caps, SonyKind kind, bool official, bool vibrates)
            : base(path, handle, caps.InputLength)
        {
            _kind = kind;
            _official = official;
            _bluetooth = caps.InputLength > 64;
            _outputLength = caps.OutputLength;
            _vibrates = vibrates && _outputLength >= 32 && (official || !_bluetooth);
            _latest.Battery = -1;
            Name = !official ? PadModels.Name(id.Vendor, Hid.ProductName(handle), kind == SonyKind.DualSense ? "PS5 controller" : "PS4 controller")
                : id.Product switch { 0x0DF2 => "DualSense Edge", 0x0E5F => "Access controller", _ => kind == SonyKind.DualSense ? "DualSense" : "DualShock 4" };
        }

        public override PadFamily Family => PadFamily.PlayStation;

        public override bool TryRead(out PadState state)
        {
            lock (_gate) state = _latest;
            return Connected && _hasReading;
        }

        protected override void Prepare(SafeFileHandle handle)
        {
            if (!_bluetooth || !_official) return;
            // Asking for this feature report switches the controller to its full Bluetooth input report.
            var feature = new byte[_kind == SonyKind.DualSense ? 41 : 37];
            feature[0] = (byte)(_kind == SonyKind.DualSense ? 0x05 : 0x02);
            Hid.HidD_GetFeature(handle, feature, feature.Length);
        }

        protected override void Report(byte[] buffer, int length)
        {
            PadState next;
            lock (_gate) next = _latest;
            if (!SonyReport.TryParse(buffer, length, _kind, _official, _bluetooth, ref next)) return;
            SonyReport.CheckTouch(ref next, ref _touchTrusted);
            lock (_gate) { _latest = next; _hasReading = true; }
        }

        public override void Rumble(float low, float high)
        {
            if (!_vibrates) return;
            lock (_writeGate)
            {
                _low = low;
                _high = high;
                _changed = true;
                if (_writing || _closed) return;
                _writing = true;
            }
            // Writing can take a while over Bluetooth, and must not hold up reading the other controllers.
            ThreadPool.QueueUserWorkItem(_ => Write());
        }

        void Write()
        {
            while (true)
            {
                float low, high;
                lock (_writeGate)
                {
                    if (!_changed || _closed)
                    {
                        _writing = false;
                        if (_closed) { _writer?.Dispose(); _writer = null; }
                        return;
                    }
                    _changed = false;
                    low = _low;
                    high = _high;
                }
                // Windows finishes one request per handle at a time, and the reading one is always waiting. So writing has its own.
                _writer ??= Hid.Open(Id, Hid.Write);
                if (_writer == null) continue;
                Send(SonyRumble.Build(_kind, _official, _bluetooth, low, high));
                if (low <= 0 && high <= 0 && _kind == SonyKind.DualSense) Send(SonyRumble.Build(_kind, _official, _bluetooth, 0, 0, false));
            }
        }

        void Send(byte[] report)
        {
            if (report.Length < _outputLength) Array.Resize(ref report, _outputLength);
            Hid.WriteFile(_writer, report, report.Length, out _, IntPtr.Zero);
        }

        protected override void Closed()
        {
            lock (_writeGate)
            {
                _closed = true;
                if (_writing) return;                // the writer closes its handle itself
                _writer?.Dispose();
                _writer = null;
            }
        }

        /// <summary>Returns null when the device is not a PlayStation style controller.</summary>
        /// <param name="busy">Set when it is one, but another program does not let go of it.</param>
        public static SonyPad TryOpen(string path, Hid.Attributes id, Hid.Caps caps, out bool busy)
        {
            busy = false;
            if (caps.InputLength < 10) return null;
            var kind = PadModels.Official(id.Vendor, id.Product);
            var official = kind != SonyKind.None;
            if (!official) kind = PadModels.Compatible(id.Vendor, id.Product);
            var ask = !official && PadModels.CanAsk(id.Vendor) && caps.IsGamepad && caps.FeatureLength >= 48;
            if (kind == SonyKind.None && !ask) return null;

            var handle = Hid.Open(path, Hid.Read | Hid.Write) ?? Hid.Open(path, Hid.Read);
            if (handle == null) { busy = true; return null; }
            var vibrates = true;
            if (ask)
            {
                var answer = new byte[64];
                answer[0] = CapabilitiesReport;
                var told = Hid.GetFeature(handle, answer) ? Describe(answer) : SonyKind.None;
                if (told != SonyKind.None) { kind = told; vibrates = (answer[4] & CanVibrate) != 0; }
            }
            if (kind != SonyKind.None) return new SonyPad(path, handle, id, caps, kind, official, vibrates);
            handle.Dispose();
            return null;
        }

        /// <summary>Licensed controllers say in this report which console they are for and what kind of thing they are.</summary>
        internal static SonyKind Describe(byte[] answer)
        {
            var gamepad = answer[5] is 0 or 7;           // the others are guitars, drums, dance mats, wheels and flight sticks
            return !gamepad ? SonyKind.None : answer[2] switch { 0x28 => SonyKind.DualSense, 0x27 => SonyKind.DualShock4, _ => SonyKind.None };
        }
    }
}
