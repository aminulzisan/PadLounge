using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PadLounge.Input
{
    internal enum SonyKind { None, DualShock4, DualSense }

    /// <summary>
    /// What is known about controller models by USB vendor and product number.
    /// The numbers come from the lists that SDL keeps (zlib licence), see THIRD-PARTY.md.
    /// </summary>
    internal static class PadModels
    {
        public const ushort Sony = 0x054C;

        /// <summary>The vendor and product number in the path of a device, for the log. Bluetooth writes the vendor with four more digits in front.</summary>
        public static string Numbers(string path)
        {
            var m = Regex.Match(path, @"vid[_&](?:0[0-9a-f]{3})?([0-9a-f]{4})_?&?pid[_&]([0-9a-f]{4})", RegexOptions.IgnoreCase);
            return m.Success ? $" ({m.Groups[1].Value}:{m.Groups[2].Value})".ToLowerInvariant() : "";
        }

        static readonly Dictionary<ushort, string> Brands = new()
        {
            [0x045E] = "Xbox", [0x2DC8] = "8BitDo", [0x9886] = "Astro", [0x358A] = "Backbone", [0x3651] = "CRKD", [0x1B1C] = "Corsair", [0x3537] = "GameSir",
            [0x0F0D] = "HORI", [0x046D] = "Logitech", [0x0738] = "Mad Catz", [0x33DF] = "Mayflash", [0x146B] = "Nacon", [0x3285] = "Nacon",
            [0x0E6F] = "PDP", [0x24C6] = "PowerA", [0x20D6] = "PowerA", [0x2C22] = "Qanba", [0x1532] = "Razer", [0x2E95] = "SCUF",
            [0x1038] = "SteelSeries", [0x044F] = "Thrustmaster", [0x10F5] = "Turtle Beach", [0x0B05] = "ASUS", [0x057E] = "Nintendo", [0x28DE] = "Steam",
        };

        // Made for the PS4 or PS5 by other companies. Most would also be recognised by asking them, see SonyPad.Ask.
        static readonly HashSet<uint> Ps5 = new()
        {
            0x0E6F0209, 0x0F0D0163, 0x0F0D0184, 0x1532100B, 0x1532100C, 0x15321012, 0x15321024, 0x15321026, 0x32850D18, 0x32850D19, 0x358A0104,
        };
        static readonly HashSet<uint> Ps4 = new()
        {
            0x0079181B, 0x044FD00E, 0x07388250, 0x07388384, 0x07388480, 0x07388481, 0x0C120E10, 0x0C120E13, 0x0C120E15, 0x0C120E20, 0x0C120EF6,
            0x0C121CF6, 0x0C121E10, 0x0C122E18, 0x0E6F0203, 0x0E6F0207, 0x0E6F020A, 0x0F0D0055, 0x0F0D005E, 0x0F0D0066, 0x0F0D0084, 0x0F0D0087,
            0x0F0D008A, 0x0F0D00EE, 0x0F0D011C, 0x0F0D0123, 0x0F0D0162, 0x0F0D0164, 0x11C04001, 0x146B0603, 0x146B0604, 0x146B0605, 0x146B0606,
            0x146B0609, 0x146B0D01, 0x146B0D02, 0x146B0D06, 0x146B0D08, 0x146B0D09, 0x146B0D10, 0x146B0D13, 0x146B1103, 0x15320401, 0x15321000,
            0x15321004, 0x15321007, 0x15321008, 0x15321009, 0x1532100A, 0x15321100, 0x20D6792A, 0x2C222000, 0x2C222300, 0x2C222303, 0x2C222500,
            0x2C222503, 0x32850D16, 0x32850D17, 0x75450104, 0x75451122, 0x98860025,
        };

        // These companies make licensed pads that can be asked what they are. Others can lock up when asked.
        static readonly HashSet<ushort> Askable = new()
        {
            0x3651, 0x0079, 0x1B1C, 0x0F0D, 0x0738, 0x33DF, 0x146B, 0x3285, 0x0E6F, 0x24C6, 0x20D6, 0x2C22, 0x3958, 0x2563, 0x20BC, 0x0C12, 0x7545,
        };

        // Wheels, flight sticks, virtual joysticks and Steam's own controllers. None of them can steer a desktop.
        static readonly HashSet<ushort> NotGamepads = new() { 0x0EB7, 0x346E, 0x231D, 0x3344, 0x068E, 0x06A3, 0x1234, 0x28DE };

        static uint Key(ushort vendor, ushort product) => (uint)vendor << 16 | product;

        public static SonyKind Official(ushort vendor, ushort product) => vendor != Sony ? SonyKind.None : product switch
        {
            0x0CE6 or 0x0DF2 or 0x0E5F => SonyKind.DualSense,
            0x05C4 or 0x05C5 or 0x09CC or 0x0BA0 => SonyKind.DualShock4,
            _ => SonyKind.None,
        };

        public static SonyKind Compatible(ushort vendor, ushort product) =>
            Ps5.Contains(Key(vendor, product)) ? SonyKind.DualSense : Ps4.Contains(Key(vendor, product)) ? SonyKind.DualShock4 : SonyKind.None;

        public static bool CanAsk(ushort vendor) => Askable.Contains(vendor);
        public static bool Ignored(ushort vendor, ushort product) =>
            NotGamepads.Contains(vendor) || vendor == 0x046D && product is 0xC24F or (>= 0xC260 and <= 0xC26F) or (>= 0xC290 and <= 0xC29F);

        /// <summary>"Razer controller", or the name the device gives itself, or the fallback.</summary>
        public static string Name(ushort vendor, string product, string fallback)
        {
            if (Brands.TryGetValue(vendor, out var brand)) return brand + " controller";
            product = (product ?? "").Trim();
            return product.Length is > 3 and <= 40 ? product : fallback;
        }

        /// <summary>The usual button order for a gamepad that is neither Xbox nor PlayStation style.</summary>
        public static PadLayout Layout(ushort vendor, ushort product, int buttons, bool pedals)
        {
            switch (Key(vendor, product))
            {
                case 0x08100001: case 0x08100003:
                    return PadLayout.Adapter;
                case 0x00790002: case 0x00790006: case 0x00790007: case 0x0079000A: case 0x00790011: case 0x00790122: case 0x80830003:
                case 0x19FAFFF0: case 0x19FA0607: case 0x20BC1260: case 0x20BC1263: case 0x20BC1264: case 0x11C05505: case 0x11C05506: case 0x11C09105:
                case 0x20E85860: case 0x25F0C121: case 0x25F083C2: case 0x25F083C3: case 0x25F083C4: case 0x25630523: case 0x25630578:
                case 0x0E8F0008: case 0x145F01C5: case 0x05B81002: case 0x1C101C17:
                    return PadLayout.Twin;
                case 0x146B5500: case 0x146B0C01: case 0x146B0302: case 0x146B0303: case 0x057E2009: case 0x13451000: case 0x13453008:
                case 0x0583A009: case 0x0583B031: case 0x1A340806: case 0x1A340809: case 0x1A340823: case 0x0C454320:
                    return PadLayout.Numbered;
                case 0x2DC83810: case 0x2DC83820: case 0x2DC82862: case 0x2DC82865: case 0x2DC83230: case 0x2DC86000: case 0x2DC86001: case 0x2DC86006:
                case 0x2DC86100: case 0x2DC86101: case 0x2DC89000: case 0x2DC89012: case 0x2DC89015: case 0x2DC89018: case 0x20029000: case 0x38200009:
                    return PadLayout.MobileSwapped;
            }
            return buttons >= 15 || pedals ? PadLayout.Mobile : PadLayout.Classic;
        }
    }
}
