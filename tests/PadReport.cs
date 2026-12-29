using System;
using System.Linq;
using System.Runtime.InteropServices;
using PadLounge.Input;

namespace PadLounge.Tests
{
    /// <summary>
    /// "PadLounge.Tests.exe pads" lists the game controllers Windows knows and how PadLounge would read each one.
    /// It only asks for descriptions, so it can run next to anything that is using the controllers.
    /// </summary>
    internal static class PadReport
    {
        public static int Run(bool descriptions)
        {
            var count = 0;
            foreach (var path in Hid.DevicePaths())
            {
                using var look = Hid.Open(path, 0);
                if (look == null || !Hid.TryDescribe(look, out var id, out var caps) || !caps.IsGamepad && !caps.IsJoystick) continue;
                count++;
                if (!Hid.HidD_GetPreparsedData(look, out var data)) continue;
                using var layout = new HidLayout(data, caps, true);
                var axes = string.Join(" ", Enum.GetValues(typeof(HidAxis)).Cast<HidAxis>().Where(layout.Has));
                var sony = PadModels.Official(id.Vendor, id.Product) is var kind && kind != SonyKind.None ? kind : PadModels.Compatible(id.Vendor, id.Product);
                var route = path.IndexOf("ig_", StringComparison.OrdinalIgnoreCase) >= 0 ? "Xbox (XInput)"
                    : sony != SonyKind.None ? sony + " format"
                    : PadModels.Ignored(id.Vendor, id.Product) ? "ignored, not a gamepad"
                    : (layout.LooksLikeGamepad(caps, id.Vendor) ? "own format, order " + PadModels.Layout(id.Vendor, id.Product, layout.ButtonCount, layout.HasPedals) : "ignored, does not look like a gamepad")
                      + (PadModels.CanAsk(id.Vendor) ? " (asked first whether it is a PS4 or PS5 model)" : "");
                Console.WriteLine($"{id.Vendor:x4}:{id.Product:x4}  {PadModels.Name(id.Vendor, Hid.ProductName(look), "Game controller")}");
                Console.WriteLine($"           {layout.ButtonCount} buttons, axes {axes}{(layout.HasHat ? ", D-pad" : "")}, reports in {caps.InputLength} out {caps.OutputLength} feature {caps.FeatureLength} bytes");
                Console.WriteLine($"           read as: {route}");
                if (!descriptions) continue;
                var raw = new byte[44 + (ushort)Marshal.ReadInt16(data, 40) + (ushort)Marshal.ReadInt16(data, 42) * 16];
                Marshal.Copy(data, raw, 0, raw.Length);
                Console.WriteLine("           " + Convert.ToBase64String(raw));
            }
            if (count == 0) Console.WriteLine("Windows lists no game controllers.");
            return 0;
        }
    }
}
