using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using PadLounge.Core;
using Microsoft.Win32.SafeHandles;

namespace PadLounge.Input
{
    /// <summary>The parts of the Windows HID, setup and file interfaces needed to find controllers and talk to them.</summary>
    internal static class Hid
    {
        public const uint Read = 0x80000000, Write = 0x40000000;
        const uint GetFeatureCode = 0x000B0192;

        [StructLayout(LayoutKind.Sequential)]
        public struct Attributes { public int Size; public ushort Vendor, Product, Version; }
        [StructLayout(LayoutKind.Sequential)]
        struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        public struct Caps
        {
            public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort LinkNodes, InputButtonCaps, InputValueCaps, InputDataIndices;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public ushort[] OtherCounts;

            /// <summary>Gamepads say so. Many older ones call themselves joysticks.</summary>
            public bool IsGamepad => UsagePage == 1 && Usage == 5;
            public bool IsJoystick => UsagePage == 1 && Usage == 4;
        }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
        [DllImport("hid.dll")] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buffer, int length);
        [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, StringBuilder text, int bytes);
        [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr data, out Caps caps);
        [DllImport("hid.dll")] public static extern int HidP_GetButtonCaps(int type, byte[] caps, ref ushort count, IntPtr data);
        [DllImport("hid.dll")] public static extern int HidP_GetValueCaps(int type, byte[] caps, ref ushort count, IntPtr data);
        [DllImport("hid.dll")] public static extern int HidP_GetUsages(int type, ushort page, ushort link, ushort[] usages, ref uint count, IntPtr data, byte[] report, uint length);
        [DllImport("hid.dll")] public static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr data, byte[] report, uint length);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid guid, string e, IntPtr parent, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int needed, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string path, uint access, int share, IntPtr security, int mode, int flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(SafeFileHandle h, byte[] buffer, int length, out int read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(SafeFileHandle h, byte[] buffer, int length, out int written, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int inputLength, byte[] output, int outputLength, out int returned, IntPtr overlapped);

        /// <summary>Opens a device next to any other program using it. Returns null when that is not possible.</summary>
        public static SafeFileHandle Open(string path, uint access)
        {
            var handle = CreateFile(path, access, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (!handle.IsInvalid) return handle;
            handle.Dispose();
            return null;
        }

        public static bool TryDescribe(SafeFileHandle h, out Attributes attributes, out Caps caps)
        {
            attributes = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
            caps = default;
            if (!HidD_GetAttributes(h, ref attributes) || !HidD_GetPreparsedData(h, out var data)) return false;
            try { return HidP_GetCaps(data, out caps) == HidLayout.Success; }
            finally { HidD_FreePreparsedData(data); }
        }

        public static string ProductName(SafeFileHandle h)
        {
            var text = new StringBuilder(127);
            return HidD_GetProductString(h, text, 2 * text.Capacity) ? text.ToString().Trim() : "";
        }

        /// <summary>Reads the feature report whose number is in the first byte. Unlike HidD_GetFeature, the buffer may be longer than the report.</summary>
        public static bool GetFeature(SafeFileHandle h, byte[] buffer) =>
            DeviceIoControl(h, GetFeatureCode, buffer, buffer.Length, buffer, buffer.Length, out var returned, IntPtr.Zero) && returned >= 47;

        public static List<string> DevicePaths()
        {
            var paths = new List<string>();
            HidD_GetHidGuid(out var guid);
            var set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, 0x12);        // present device interfaces
            if (set == new IntPtr(-1)) return paths;
            try
            {
                var data = new InterfaceData { Size = Marshal.SizeOf(typeof(InterfaceData)) };
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data); i++)
                {
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out var needed, IntPtr.Zero);
                    if (needed <= 0) continue;
                    var detail = Marshal.AllocHGlobal(needed);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, detail, needed, out _, IntPtr.Zero))
                            paths.Add(Marshal.PtrToStringUni(detail + 4));
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }
    }

    /// <summary>A controller read straight from its HID interface on a thread of its own.</summary>
    internal abstract class HidDevicePad : IPad
    {
        readonly SafeFileHandle _handle;
        readonly int _reportLength;
        volatile bool _connected = true;

        protected HidDevicePad(string path, SafeFileHandle handle, int reportLength)
        {
            Id = path;
            _handle = handle;
            _reportLength = reportLength;
        }

        public string Id { get; }
        public string Name { get; protected set; }
        public abstract PadFamily Family { get; }
        public bool Connected => _connected;
        public abstract bool TryRead(out PadState state);
        public virtual void Rumble(float low, float high) { }

        /// <summary>Runs on the reading thread before the first report.</summary>
        protected virtual void Prepare(SafeFileHandle handle) { }
        protected abstract void Report(byte[] buffer, int length);
        protected virtual void Closed() { }

        public void Start() => new Thread(ReadLoop) { IsBackground = true, Name = Name }.Start();

        /// <summary>Stops reading. The pad then reports itself as disconnected.</summary>
        public void Close()
        {
            _connected = false;
            if (_handle != null && !_handle.IsClosed) Hid.CancelIoEx(_handle, IntPtr.Zero);
        }

        void ReadLoop()
        {
            try
            {
                Prepare(_handle);
                var buffer = new byte[_reportLength];
                while (_connected && Hid.ReadFile(_handle, buffer, buffer.Length, out var read, IntPtr.Zero)) Report(buffer, read);
            }
            catch (Exception ex) { Log.Error("Reading " + Name, ex); }
            _connected = false;
            _handle.Dispose();
            Closed();
        }
    }
}
