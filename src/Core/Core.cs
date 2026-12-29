using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

[assembly: System.Reflection.AssemblyTitle("PadLounge")]
[assembly: System.Reflection.AssemblyProduct("PadLounge")]
[assembly: System.Reflection.AssemblyDescription("Controller launcher and desktop control for Windows")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (C) 2026 aminulzisan. Free software under the GNU GPL 3.0.")]
[assembly: System.Reflection.AssemblyVersion("0.9.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.9.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace System.Runtime.CompilerServices
{
    // Lets the C# compiler emit init-only properties on .NET Framework.
    internal static class IsExternalInit { }
}

namespace PadLounge.Core
{
    internal static class MathX
    {
        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
        public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    }

    internal static class Clock
    {
        static readonly System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();
        public static long Ms => Watch.ElapsedMilliseconds;
        public static long UnixNow => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    internal static class Log
    {
        static readonly object Gate = new();
        static string _path;

        public static void Open(string dataDir)
        {
            _path = Path.Combine(dataDir, "padlounge.log");
            try
            {
                var info = new FileInfo(_path);
                if (info.Exists && info.Length > 512 * 1024) info.Delete();
            }
            catch (IOException) { }
        }

        public static void Info(string message) => Write("info ", message);
        public static void Warn(string message) => Write("warn ", message);
        public static void Error(string what, Exception ex) => Write("error", what + ": " + ex);

        static void Write(string level, string message)
        {
            if (_path == null) return;
            lock (Gate)
            {
                try { File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}"); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal static class Json
    {
        static JavaScriptSerializer New() => new() { MaxJsonLength = 64 * 1024 * 1024, RecursionLimit = 64 };

        public static T Read<T>(string path) where T : class
        {
            try { return File.Exists(path) ? New().Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)) : null; }
            catch (Exception ex)
            {
                // Keep the damaged file so nothing the user set up is silently lost.
                Log.Error("Could not read " + Path.GetFileName(path), ex);
                try { File.Copy(path, path + ".bad", true); } catch (IOException) { }
                return null;
            }
        }

        public static Dictionary<string, object> ReadObject(string path) =>
            New().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;

        public static object[] ReadArray(string path) => New().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as object[];

        /// <summary>Writes to a temporary file first, so a power cut cannot leave a half-written file.</summary>
        public static void Write(string path, object value)
        {
            try
            {
                var temp = path + ".tmp";
                File.WriteAllText(temp, New().Serialize(value), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Error("Could not write " + Path.GetFileName(path), ex);
            }
        }
    }

    internal sealed class Options
    {
        public string DataDir;
        public bool Simulate;
        public bool OffScreen;
        public bool Startup;
        /// <summary>For pictures: shows only the library saved in the data folder and a fixed clock.</summary>
        public bool Demo;
        public int WindowWidth, WindowHeight;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "--data" when i + 1 < args.Length: o.DataDir = Path.GetFullPath(args[++i]); break;
                    case "--sim": o.Simulate = true; break;
                    case "--offscreen": o.OffScreen = o.Simulate = true; break;
                    case "--startup": o.Startup = true; break;
                    case "--demo": o.Demo = true; break;
                    case "--windowed" when i + 1 < args.Length:
                        var p = args[++i].Split('x');
                        if (p.Length == 2 && int.TryParse(p[0], out var w) && int.TryParse(p[1], out var h)) { o.WindowWidth = w; o.WindowHeight = h; }
                        break;
                }
            }
            if (o.DataDir == null)
            {
                // A "data" folder next to the exe makes PadLounge fully portable.
                var portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                o.DataDir = Directory.Exists(portable)
                    ? portable
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadLounge");
            }
            return o;
        }
    }
}
