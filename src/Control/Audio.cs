using System;
using System.Runtime.InteropServices;
using PadLounge.Core;

namespace PadLounge.Control
{
    /// <summary>Master volume of the default speakers or headphones.</summary>
    internal static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float level);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        static T With<T>(Func<IAudioEndpointVolume, T> use, T fallback)
        {
            object enumerator = null, endpoint = null;
            IMMDevice device = null;
            try
            {
                enumerator = new DeviceEnumerator();
                if (((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return fallback;
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out endpoint) != 0) return fallback;
                return use((IAudioEndpointVolume)endpoint);
            }
            catch (COMException ex) { Log.Error("Audio", ex); return fallback; }
            finally
            {
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        // Test runs change these instead of the real volume.
        static int _pretendVolume = 40;
        static bool _pretendMute;

        /// <summary>Volume from 0 to 100, or -1 when there is no output device.</summary>
        public static int Volume
        {
            get => SystemActions.DryRun ? _pretendVolume : With(v => v.GetMasterVolumeLevelScalar(out var level) == 0 ? (int)Math.Round(level * 100) : -1, -1);
            set { if (SystemActions.DryRun) _pretendVolume = value; else With(v => { var none = Guid.Empty; return v.SetMasterVolumeLevelScalar(MathX.Clamp(value, 0, 100) / 100f, ref none); }, -1); }
        }

        public static bool Muted
        {
            get => SystemActions.DryRun ? _pretendMute : With(v => v.GetMute(out var mute) == 0 && mute, false);
            set { if (SystemActions.DryRun) _pretendMute = value; else With(v => { var none = Guid.Empty; return v.SetMute(value, ref none); }, -1); }
        }
    }
}
