using System;
using System.Runtime.InteropServices;
using PadLounge.Core;

namespace PadLounge.Input
{
    /// <summary>Xbox controllers and every pad that presents itself as one.</summary>
    internal sealed class XInputPad : IPad
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Gamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)]
        struct State { public uint Packet; public Gamepad Pad; public uint Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct Vibration { public ushort Low, High; }
        [StructLayout(LayoutKind.Sequential)]
        struct BatteryInfo { public byte Type, Level; }

        // Ordinal 100 is XInputGetState plus the Guide button, which the documented function hides.
        [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern uint GetStateEx(uint user, out State state);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")] static extern uint SetState(uint user, ref Vibration vibration);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")] static extern uint GetBattery(uint user, byte type, out BatteryInfo info);

        [StructLayout(LayoutKind.Sequential)]
        struct Capabilities { public byte Type, SubType; public ushort Flags; public Gamepad Pad; public Vibration Motors; public ushort Vendor, Product, Version, Unused1; public uint Unused2; }
        // Not documented, but it is the only way to learn which company made the controller.
        [DllImport("xinput1_4.dll", EntryPoint = "#108")] static extern uint GetCapabilitiesEx(uint one, uint user, uint flags, out Capabilities capabilities);

        const string AnyName = "Xbox controller";
        const int RetryMs = 1500;
        readonly uint _slot;
        long _nextTry, _nextBattery;
        int _battery = -1;
        bool _charging;

        public XInputPad(uint slot) => _slot = slot;

        public string Id => "xinput" + _slot;
        public string Name { get; private set; } = AnyName;
        public PadFamily Family => PadFamily.Xbox;
        public bool Connected { get; private set; }

        public bool TryRead(out PadState s)
        {
            s = default;
            var now = Clock.Ms;
            // Asking about an empty slot is slow, so only do it now and then.
            if (!Connected && now < _nextTry) return false;
            if (GetStateEx(_slot, out var raw) != 0)
            {
                Connected = false;
                _nextTry = now + RetryMs + _slot * 90;
                return false;
            }
            if (!Connected) Name = ReadName();
            Connected = true;
            if (now >= _nextBattery) { _nextBattery = now + 30000; ReadBattery(); }

            s = Convert(raw.Pad.Buttons, raw.Pad.LT, raw.Pad.RT, raw.Pad.LX, raw.Pad.LY, raw.Pad.RX, raw.Pad.RY);
            s.Battery = _battery;
            s.Charging = _charging;
            return true;
        }

        internal static PadState Convert(ushort b, byte lt, byte rt, short lx, short ly, short rx, short ry)
        {
            PadButton o = 0;
            void Map(int mask, PadButton target) { if ((b & mask) != 0) o |= target; }
            Map(0x0001, PadButton.Up); Map(0x0002, PadButton.Down); Map(0x0004, PadButton.Left); Map(0x0008, PadButton.Right);
            Map(0x0010, PadButton.Menu); Map(0x0020, PadButton.View); Map(0x0040, PadButton.L3); Map(0x0080, PadButton.R3);
            Map(0x0100, PadButton.L1); Map(0x0200, PadButton.R1); Map(0x0400, PadButton.Guide);
            Map(0x1000, PadButton.A); Map(0x2000, PadButton.B); Map(0x4000, PadButton.X); Map(0x8000, PadButton.Y);
            return new PadState
            {
                Buttons = o,
                LX = Axis(lx), LY = Axis(ly), RX = Axis(rx), RY = Axis(ry),
                L2 = lt / 255f, R2 = rt / 255f,
                Battery = -1,
            };
        }

        static float Axis(short v) => v < 0 ? v / 32768f : v / 32767f;

        string ReadName()
        {
            try { return GetCapabilitiesEx(1, _slot, 0, out var c) == 0 ? PadModels.Name(c.Vendor, null, AnyName) : AnyName; }
            catch (EntryPointNotFoundException) { return AnyName; }
        }

        void ReadBattery()
        {
            _battery = -1;
            _charging = false;
            if (GetBattery(_slot, 0, out var info) != 0) return;
            if (info.Type == 1) { _charging = true; return; }              // wired
            if (info.Type == 2 || info.Type == 3) _battery = info.Level switch { 0 => 5, 1 => 30, 2 => 65, _ => 100 };
        }

        public void Rumble(float low, float high)
        {
            if (!Connected) return;
            var v = new Vibration { Low = (ushort)(MathX.Clamp(low, 0, 1) * 65535), High = (ushort)(MathX.Clamp(high, 0, 1) * 65535) };
            SetState(_slot, ref v);
        }
    }
}
