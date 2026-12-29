using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace PadLounge.Tests
{
    [AttributeUsage(AttributeTargets.Method)] internal sealed class TestAttribute : Attribute { }

    internal static class Check
    {
        public static void Equal<T>(T expected, T actual, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what} expected <{expected}> but got <{actual}>");
        }
        public static void True(bool condition, string what) { if (!condition) throw new Exception(what); }
        public static void Near(double expected, double actual, double tolerance, string what = "")
        {
            if (Math.Abs(expected - actual) > tolerance) throw new Exception($"{what} expected about {expected} but got {actual}");
        }
    }

    internal static class TestProgram
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.FirstOrDefault() == "scan") return Scan();
            if (args.FirstOrDefault() == "pads") return PadReport.Run(args.Contains("--description"));
            if (args.FirstOrDefault() == "desktop") return DesktopTest.Run();
            if (args.FirstOrDefault() == "real") return DesktopTest.RunReal(args[1], args[2]);
            int passed = 0, failed = 0;
            var time = Stopwatch.StartNew();
            foreach (var test in typeof(TestProgram).Assembly.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                         .Where(m => m.GetCustomAttribute<TestAttribute>() != null).OrderBy(m => m.DeclaringType.Name))
            {
                try { test.Invoke(null, null); passed++; }
                catch (TargetInvocationException ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL {test.DeclaringType.Name}.{test.Name}: {ex.InnerException.Message}");
                }
            }
            Console.WriteLine($"{passed} passed, {failed} failed in {time.ElapsedMilliseconds} ms");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>Lists what the scanners find on this PC, for checking by eye.</summary>
        static int Scan()
        {
            var time = Stopwatch.StartNew();
            var items = Library.Scanners.ScanAll();
            foreach (var i in items.OrderBy(i => i.ScannedKind).ThenBy(i => i.Name))
                Console.WriteLine($"{i.ScannedKind,-5} {i.Source,-11} {i.Name,-48} {(i.Cover != null ? "C" : "-")}{(i.Hero != null ? "H" : "-")}{(i.Logo != null ? "L" : "-")} last={i.SourceLastPlayed} secs={i.SourcePlaySeconds} {i.Id}");
            Console.WriteLine($"{items.Count} items in {time.ElapsedMilliseconds} ms");
            return 0;
        }
    }
}
