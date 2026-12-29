using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Security.Principal;
using PadLounge.Core;
using Microsoft.Win32;

namespace PadLounge.Control
{
    /// <summary>Power, brightness, startup and other machine-level switches.</summary>
    internal static class SystemActions
    {
        /// <summary>When set, power actions are logged instead of carried out. Used by automated tests.</summary>
        public static bool DryRun;

        static bool Skip(string what)
        {
            Log.Info((DryRun ? "Dry run: " : "") + what);
            return DryRun;
        }

        public static void Sleep() { if (!Skip("Sleep")) Native.SetSuspendState(false, false, false); }
        public static void Lock() { if (!Skip("Lock")) Native.LockWorkStation(); }
        public static void SignOut() { if (!Skip("Sign out")) Run("shutdown.exe", "/l"); }
        public static void Restart() { if (!Skip("Restart")) Run("shutdown.exe", "/r /t 0"); }
        public static void ShutDown() { if (!Skip("Shut down")) Run("shutdown.exe", "/s /t 0"); }

        public static bool Run(string file, string arguments = "")
        {
            if (DryRun) { Skip("Run " + file + " " + arguments); return true; }
            try
            {
                using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Normal });
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is System.IO.FileNotFoundException)
            {
                Log.Error("Could not start " + file, ex);
                return false;
            }
        }

        // ---- Brightness (laptop and tablet panels) ---------------------------------------------------------------

        /// <summary>Brightness from 0 to 100, or -1 when the display does not support it.</summary>
        public static int GetBrightness()
        {
            try
            {
                using var search = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
                using var results = search.Get();
                foreach (ManagementObject o in results) using (o) return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch (Exception ex) when (ex is ManagementException || ex is System.Runtime.InteropServices.COMException || ex is UnauthorizedAccessException) { }
            return -1;
        }

        public static void SetBrightness(int percent)
        {
            if (DryRun) return;
            try
            {
                using var search = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE");
                using var results = search.Get();
                foreach (ManagementObject o in results) using (o) o.InvokeMethod("WmiSetBrightness", new object[] { 0u, (byte)MathX.Clamp(percent, 0, 100) });
            }
            catch (Exception ex) when (ex is ManagementException || ex is System.Runtime.InteropServices.COMException || ex is UnauthorizedAccessException)
            {
                Log.Error("Brightness", ex);
            }
        }

        // ---- Startup and permissions -----------------------------------------------------------------------------

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string GameBarKey = @"Software\Microsoft\GameBar";
        static string ExePath => Process.GetCurrentProcess().MainModule.FileName;

        public static bool StartsWithWindows
        {
            get { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue("PadLounge") is string; }
            set
            {
                if (Skip("Start with Windows: " + value)) return;
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) key.SetValue("PadLounge", $"\"{ExePath}\" --startup");
                else key.DeleteValue("PadLounge", false);
            }
        }

        /// <summary>Whether Windows opens Xbox Game Bar when you press the Xbox button.</summary>
        public static bool GameBarUsesGuide
        {
            get { using var key = Registry.CurrentUser.OpenSubKey(GameBarKey); return !(key?.GetValue("UseNexusForGameBarEnabled") is int v) || v != 0; }
            set
            {
                if (Skip("Game Bar uses the Xbox button: " + value)) return;
                using var key = Registry.CurrentUser.CreateSubKey(GameBarKey);
                key.SetValue("UseNexusForGameBarEnabled", value ? 1 : 0, RegistryValueKind.DWord);
            }
        }

        public static readonly bool IsAdministrator = CheckAdministrator();

        static bool CheckAdministrator()
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>Starts an elevated copy. Windows shows its own approval prompt, and declining it changes nothing.</summary>
        public static bool RestartAsAdministrator()
        {
            if (Skip("Restart as administrator")) return false;
            try
            {
                using var p = Process.Start(new ProcessStartInfo(ExePath, "--startup") { UseShellExecute = true, Verb = "runas" });
                return true;
            }
            catch (Win32Exception) { return false; }
        }
    }
}
