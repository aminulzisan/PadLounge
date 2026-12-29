using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using PadLounge.Core;
using PadLounge.Input;

namespace PadLounge.Tests
{
    /// <summary>PS4 and PS5 controllers, including those made by other companies.</summary>
    internal static class PlayStationFormatTests
    {
        static byte[] Idle(int length, byte id, int o)
        {
            var r = new byte[length];
            r[0] = id;
            for (int i = 0; i < 4; i++) r[o + i] = 128;
            return r;
        }

        [Test] static void OtherMakesOfPs5ControllerKeepTouchAndBatteryElsewhere()
        {
            var r = Idle(64, 0x01, 1);
            r[8] = 0x20 | 8;                                                     // cross
            r[30] = 0x07;                                                        // battery at 70% and in use
            r[32] = 0x03; r[33] = 0x11; r[34] = 0x20; r[35] = 0x04;              // a finger
            r[53] = 0xFF;                                                        // where a real DualSense has its battery
            var s = new PadState();
            Check.True(SonyReport.TryParse(r, 64, SonyKind.DualSense, false, false, ref s), "should parse");
            Check.Equal(PadButton.A, s.Buttons);
            Check.Equal(true, s.TouchActive); Check.Equal(0x011, s.TouchX); Check.Equal(0x042, s.TouchY);
            Check.Equal(75, s.Battery); Check.Equal(false, s.Charging);
        }

        [Test] static void BatteryIsLeftOutWhenTheControllerDoesNotSay()
        {
            var s = new PadState();
            foreach (var power in new byte[] { 0x00, 0x0C })
            {
                var r = Idle(64, 0x01, 1);
                r[30] = power;
                SonyReport.TryParse(r, 64, SonyKind.DualSense, false, false, ref s);
                Check.Equal(-1, s.Battery, "PS5 style with " + power);
            }
            SonyReport.TryParse(Idle(64, 0x01, 1), 64, SonyKind.DualShock4, false, false, ref s);
            Check.Equal(-1, s.Battery, "PS4 style");
            SonyReport.TryParse(Idle(64, 0x01, 1), 64, SonyKind.DualShock4, true, false, ref s);
            Check.Equal(0, s.Battery, "an empty DualShock 4 is really empty");
        }

        [Test] static void MissingTouchpadIsNotAFinger()
        {
            var trusted = false;
            var s = new PadState { TouchActive = true };
            SonyReport.CheckTouch(ref s, ref trusted);
            Check.Equal(false, s.TouchActive, "before the touchpad has shown that it works");
            s.TouchActive = false; SonyReport.CheckTouch(ref s, ref trusted);
            s.TouchActive = true; SonyReport.CheckTouch(ref s, ref trusted);
            Check.Equal(true, s.TouchActive, "afterwards");
        }

        [Test] static void ControllersSayWhatTheyAre()
        {
            static SonyKind Ask(byte console, byte type) => SonyPad.Describe(new byte[] { 3, 0x21, console, 0, 0x08, type, 0, 0 });
            Check.Equal(SonyKind.DualSense, Ask(0x28, 0));
            Check.Equal(SonyKind.DualShock4, Ask(0x27, 0));
            Check.Equal(SonyKind.DualShock4, Ask(0x27, 7), "arcade stick");
            Check.Equal(SonyKind.None, Ask(0x27, 1), "guitar");
            Check.Equal(SonyKind.None, Ask(0x26, 0), "unknown console");
        }

        [Test] static void ModelsAreRecognised()
        {
            Check.Equal(SonyKind.DualSense, PadModels.Official(0x054C, 0x0CE6));
            Check.Equal(SonyKind.DualSense, PadModels.Official(0x054C, 0x0DF2));
            Check.Equal(SonyKind.DualShock4, PadModels.Official(0x054C, 0x09CC));
            Check.Equal(SonyKind.None, PadModels.Official(0x054C, 0x0268), "the PS3 controller needs a driver");
            Check.Equal(SonyKind.DualSense, PadModels.Compatible(0x1532, 0x100B));
            Check.Equal(SonyKind.DualShock4, PadModels.Compatible(0x146B, 0x0D01));
            Check.Equal("Razer controller", PadModels.Name(0x1532, "x", "y"));
            Check.Equal("Zen Pad", PadModels.Name(0x9999, " Zen Pad ", "y"));
            Check.Equal("Game controller", PadModels.Name(0x9999, "", "Game controller"));
        }

        [Test] static void VibrationReports()
        {
            var r = SonyRumble.Build(SonyKind.DualSense, true, false, 1, 0.5f);
            Check.Equal(48, r.Length); Check.Equal((byte)0x02, r[0]); Check.Equal((byte)0x03, r[1]);
            Check.Equal((byte)63, r[3], "light motor"); Check.Equal((byte)127, r[4], "strong motor");
            Check.Equal((byte)0, SonyRumble.Build(SonyKind.DualSense, true, false, 0, 0, false)[1], "hands the motors back");

            r = SonyRumble.Build(SonyKind.DualShock4, true, false, 1, 0.5f);
            Check.Equal(32, r.Length); Check.Equal((byte)0x05, r[0]); Check.Equal((byte)0x01, r[1]);
            Check.Equal((byte)127, r[4]); Check.Equal((byte)255, r[5]);

            foreach (var kind in new[] { SonyKind.DualSense, SonyKind.DualShock4 })
            {
                r = SonyRumble.Build(kind, true, true, 1, 1);
                Check.Equal(78, r.Length);
                Check.Equal(SonyRumble.Checksum(r, 74), BitConverter.ToUInt32(r, 74), kind + " checksum");
            }
        }

        [Test] static void ChecksumIsTheStandardOne()
        {
            // The checksum starts with a header byte of A2. Working back from the published check value of CRC-32 proves the rest.
            uint Plain(IEnumerable<byte> data)
            {
                var crc = 0xFFFFFFFF;
                foreach (var b in data) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
                return ~crc;
            }
            var text = System.Text.Encoding.ASCII.GetBytes("123456789");
            Check.Equal(0xCBF43926, Plain(text));
            Check.Equal(Plain(new byte[] { 0xA2 }.Concat(text)), SonyRumble.Checksum(text, text.Length));
        }
    }

    /// <summary>Gamepads that are neither Xbox nor PlayStation style.</summary>
    internal static class OtherGamepadTests
    {
        static HidReading Pad(ulong buttons = 0, int hat = 0, params (HidAxis Axis, float Value)[] axes)
        {
            var r = new HidReading { Buttons = buttons, Hat = hat };
            foreach (var a in new[] { HidAxis.X, HidAxis.Y, HidAxis.Z, HidAxis.Rz }) r[a] = 0.5f;
            foreach (var (axis, value) in axes) r[axis] = value;
            return r;
        }
        static ulong Bit(int n) => 1UL << n;
        const int All = 0x1FF;

        [Test] static void EveryLayoutFindsItsButtons()
        {
            static PadButton Press(PadLayout layout, int button) => PadMap.For(layout, Pad()).Apply(Pad(Bit(button)), All).Buttons;
            Check.Equal(PadButton.X, Press(PadLayout.Classic, 0)); Check.Equal(PadButton.A, Press(PadLayout.Classic, 1));
            Check.Equal(PadButton.Menu, Press(PadLayout.Classic, 9)); Check.Equal(PadButton.Guide, Press(PadLayout.Classic, 12));
            Check.Equal(PadButton.Y, Press(PadLayout.Twin, 0)); Check.Equal(PadButton.A, Press(PadLayout.Twin, 2));
            Check.Equal(PadButton.A, Press(PadLayout.Mobile, 0)); Check.Equal(PadButton.X, Press(PadLayout.Mobile, 3)); Check.Equal(PadButton.L1, Press(PadLayout.Mobile, 6));
            Check.Equal(PadButton.A, Press(PadLayout.MobileSwapped, 1)); Check.Equal(PadButton.R3, Press(PadLayout.MobileSwapped, 14));
            Check.Equal(PadButton.A, Press(PadLayout.Numbered, 0)); Check.Equal(PadButton.X, Press(PadLayout.Numbered, 2));
            Check.Equal(PadButton.L1, Press(PadLayout.Adapter, 6));
            Check.Near(1, PadMap.For(PadLayout.Adapter, Pad()).Apply(Pad(Bit(5)), All).R2, 0, "right trigger of an adapter");
        }

        [Test] static void EveryLayoutUsesEachButtonOnce()
        {
            foreach (PadLayout layout in Enum.GetValues(typeof(PadLayout)))
            {
                var map = PadMap.For(layout, Pad());
                var seen = new List<string>();
                for (int i = 0; i < 16; i++)
                {
                    var s = map.Apply(Pad(Bit(i)), All);
                    var what = s.L2 > 0 ? "L2" : s.R2 > 0 ? "R2" : s.Buttons == 0 ? null : s.Buttons.ToString();
                    if (what != null) seen.Add(what);
                }
                Check.Equal(seen.Count, seen.Distinct().Count(), layout + ": " + string.Join(" ", seen));
                foreach (var need in new[] { "A", "B", "X", "Y", "L1", "R1", "L2", "R2", "View", "Menu", "L3", "R3" }) Check.True(seen.Contains(need), layout + " has no " + need);
            }
        }

        [Test] static void SticksAndDirections()
        {
            var map = PadMap.For(PadLayout.Classic, Pad());
            var s = map.Apply(Pad(0, HidReading.HatUp | HidReading.HatLeft, (HidAxis.X, 1), (HidAxis.Y, 0), (HidAxis.Z, 0), (HidAxis.Rz, 1)), All);
            Check.Equal(PadButton.Up | PadButton.Left, s.Buttons);
            Check.Near(1, s.LX, 1e-6); Check.Near(1, s.LY, 1e-6); Check.Near(-1, s.RX, 1e-6); Check.Near(-1, s.RY, 1e-6);
            Check.Equal(-1, s.Battery);
        }

        [Test] static void TriggersAreNotTakenForTheRightStick()
        {
            // Z and Rz rest at zero here, so they are triggers and the right stick is on Rx and Ry.
            var rest = Pad(0, 0, (HidAxis.Z, 0), (HidAxis.Rz, 0), (HidAxis.Rx, 0.5f), (HidAxis.Ry, 0.5f));
            var map = PadMap.For(PadLayout.Classic, rest);
            var s = map.Apply(Pad(0, 0, (HidAxis.Z, 0.6f), (HidAxis.Rz, 0), (HidAxis.Rx, 1), (HidAxis.Ry, 0.5f)), All);
            Check.Near(0.6, s.L2, 1e-6); Check.Near(0, s.R2, 1e-6); Check.Near(1, s.RX, 1e-6);

            // And the other way round.
            rest = Pad(0, 0, (HidAxis.Rx, 0), (HidAxis.Ry, 0));
            s = PadMap.For(PadLayout.Classic, rest).Apply(Pad(0, 0, (HidAxis.Z, 1), (HidAxis.Rx, 0), (HidAxis.Ry, 0.8f)), All);
            Check.Near(0.8, s.R2, 1e-6); Check.Near(1, s.RX, 1e-6);

            var pedals = Pad(0, 0, (HidAxis.Brake, 0), (HidAxis.Accelerator, 0));
            s = PadMap.For(PadLayout.Mobile, pedals).Apply(Pad(0, 0, (HidAxis.Brake, 0.4f), (HidAxis.Accelerator, 0.9f)), All);
            Check.Near(0.4, s.L2, 1e-6); Check.Near(0.9, s.R2, 1e-6);
        }

        [Test] static void SavedMapsAreCheckedBeforeUse()
        {
            const string good = "A=b1;Up=h1;L2=b6|Rx;LX=+X;LY=-Y;R2=~Slider";
            Check.Equal(good, PadMap.Parse(good).Text);
            foreach (var bad in new[] { null, "", "B=b1", "A=", "A=b", "A=b64", "A=b-1", "A=q3", "A=h3", "A=+Nothing", "A=b1;Fire=b2", "A=b1;=b2", "A=+3", "A=b1|" })
                Check.True(PadMap.Parse(bad) == null, "accepted " + bad);
        }

        static HidPad NewPad(string map = null) => new("test", null, 0, null, PadLayout.Classic, "Test", "0000:0000", map);

        [Test] static void NothingHappensUntilAButtonIsPressed()
        {
            var pad = NewPad();
            pad.Accept(Pad());
            Check.True(!pad.TryRead(out _), "untouched");
            pad.Accept(Pad(0, 0, (HidAxis.X, 1)));
            Check.True(!pad.TryRead(out _), "a stick is not enough");
            pad.Accept(Pad(0xFFFF));
            Check.True(!pad.TryRead(out _), "all buttons at once is not a person");
            pad.Accept(Pad(Bit(1)));
            Check.True(pad.TryRead(out var s), "a button is");
            Check.Equal(PadButton.A, s.Buttons);
        }

        [Test] static void AnAxisThatNeverRestsInTheMiddleIsNoStick()
        {
            var pad = NewPad();
            pad.Accept(Pad(0, 0, (HidAxis.X, 0)));
            pad.Accept(Pad(Bit(1), 0, (HidAxis.X, 0)));
            pad.TryRead(out var s);
            Check.Near(0, s.LX, 0, "stuck axis");
            pad.Accept(Pad(0, 0, (HidAxis.X, 0.5f)));
            pad.Accept(Pad(0, 0, (HidAxis.X, 0)));
            pad.TryRead(out s);
            Check.Near(-1, s.LX, 1e-6, "after it was in the middle");
        }

        [Test] static void SetupHidesTheGamepadUntilItIsLetGo()
        {
            var pad = NewPad();
            pad.Accept(Pad()); pad.Accept(Pad(Bit(1)));
            pad.Learning = true;
            pad.TryRead(out var s); Check.Equal(PadButton.None, s.Buttons, "while learning");
            pad.Learning = false;
            pad.TryRead(out s); Check.Equal(PadButton.None, s.Buttons, "still held");
            pad.Accept(Pad()); pad.TryRead(out _);
            pad.Accept(Pad(Bit(1))); pad.TryRead(out s); Check.Equal(PadButton.A, s.Buttons, "pressed anew");
        }

        [Test] static void ValuesAreScaled()
        {
            float S(uint raw, int bits, int min, int max) => HidLayout.Scale(raw, bits, min, max, out _);
            Check.Near(0.5, S(128, 8, 0, 255), 0.01); Check.Near(1, S(255, 8, 0, 255), 1e-6);
            Check.Near(0, S(0x8000, 16, -32768, 32767), 1e-6); Check.Near(1, S(0x7FFF, 16, -32768, 32767), 1e-6); Check.Near(0.5, S(0, 16, -32768, 32767), 0.001);
            Check.Near(0, S(0x81, 8, -127, 127), 1e-6);
            Check.Near(1, S(0xFFFF, 16, 0, 0xFFFF), 1e-6);
            HidLayout.Scale(8, 4, 0, 7, out var inside); Check.Equal(false, inside, "a D-pad at rest is out of range");
        }

        // How a widely sold Xbox compatible controller describes itself to Windows: 10 buttons, 5 axes and a D-pad that counts from 1 to 8.
        const string Description = "SGlkUCBLRFIFAAEAAAAAAAAABwAHAA8ABwAAAAcAAAAHAAAABwAAANgCBAABAAAAEAABAAMAEAACAAAABQABAAEAAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAxADEAAAAAAAAAAAAAAAAAAAAAAAAAAAD/////AAAAAP////8AAAAAAAAAAAEAAAAQAAEAAQAQAAIAAAADAAEAAQAAAAgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADAAMAAAAAAAAAAAAAEAAQAAAAAAAAAAAP////8AAAAA/////wAAAAAAAAAAAQAAABAAAQAHABAAAgAAAAkAAgABAAAACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAANAA0AAAAAAAAAAAAAgACAAAAAAAAAAAA/////wAAAAD/////AAAAAAAAAAABAAAAEAABAAUAEAACAAAABwACAAEAAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAzADMAAAAAAAAAAAADAAMAAAAAAAAAAAD/////AAAAAP////8AAAAAAAAAAAEAAAAQAAEACQAQAAIAAAALAAMAAQAAAAgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADIAMgAAAAAAAAAAAAQABAAAAAAAAAAAAP////8AAAAA/////wAAAAAAAAAACQAAAAEACgALAAoAAgAAAA0AAAABAAUAHAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAKAAAAAAAAAAAABQAOAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAACBAABAAwABABCAAAADQAAAAEABQAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA5ADkAAAAAAAAAAAAPAA8AAQAAAAEAAAAIAAAAAAAAADsQAAAOAAAAAAAAAAUAAQAAAAMAAAADAAEAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAABAAAAAAAAAAAAAQAAAAAAAgAAAAAAAAA=";

        [DllImport("hid.dll")] static extern int HidP_SetUsages(int type, ushort page, ushort link, ushort[] usages, ref uint count, IntPtr data, byte[] report, uint length);
        [DllImport("hid.dll")] static extern int HidP_SetUsageValue(int type, ushort page, ushort link, ushort usage, uint value, IntPtr data, byte[] report, uint length);

        [Test] static void WindowsReadsAGamepadFromItsDescription()
        {
            var raw = Convert.FromBase64String(Description);
            var data = Marshal.AllocHGlobal(raw.Length);
            try
            {
                Marshal.Copy(raw, 0, data, raw.Length);
                Check.Equal(HidLayout.Success, Hid.HidP_GetCaps(data, out var caps));
                using var layout = new HidLayout(data, caps, false);
                Check.Equal(10, layout.ButtonCount); Check.Equal(true, layout.HasHat); Check.Equal(false, layout.HasPedals);
                Check.True(layout.Has(HidAxis.X) && layout.Has(HidAxis.Rx) && layout.Has(HidAxis.Z) && !layout.Has(HidAxis.Rz), "axes");
                Check.True(layout.LooksLikeGamepad(caps, 0x1234), "is a gamepad");

                // Windows itself writes the report, PadLounge reads it back.
                var report = new byte[caps.InputLength];
                uint two = 2;
                Check.Equal(HidLayout.Success, HidP_SetUsages(0, 9, 0, new ushort[] { 1, 10 }, ref two, data, report, (uint)report.Length));
                Check.Equal(HidLayout.Success, HidP_SetUsageValue(0, 1, 0, 0x30, 0xFFFF, data, report, (uint)report.Length));
                Check.Equal(HidLayout.Success, HidP_SetUsageValue(0, 1, 0, 0x31, 0x8000, data, report, (uint)report.Length));
                Check.Equal(HidLayout.Success, HidP_SetUsageValue(0, 1, 0, 0x39, 4, data, report, (uint)report.Length));
                var r = layout.Read(report, new HidReading());
                Check.Equal(Bit(0) | Bit(9), r.Buttons); Check.Equal(HidReading.HatRight | HidReading.HatDown, r.Hat);
                Check.Near(1, r[HidAxis.X], 1e-6); Check.Near(0.5, r[HidAxis.Y], 0.001); Check.Near(0, r[HidAxis.Rx], 1e-6);
                Check.True(float.IsNaN(r[HidAxis.Rz]), "an axis that is not there");

                r = layout.Read(new byte[caps.InputLength], r);
                Check.Equal(0UL, r.Buttons); Check.Equal(0, r.Hat, "D-pad let go");
            }
            finally { Marshal.FreeHGlobal(data); }
        }
    }

    /// <summary>The questions of the setup screen, answered by a made-up gamepad with a made-up clock.</summary>
    internal static class PadSetupTests
    {
        [Test] static void NumbersForTheLog()
        {
            Check.Equal(" (054c:0ce6)", PadModels.Numbers(@"\\?\hid#vid_054c&pid_0ce6&mi_03#8&2f3b"));
            Check.Equal(" (054c:0ce6)", PadModels.Numbers(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002054c_pid&0ce6#9&1"));
            Check.Equal("", PadModels.Numbers("XInput 0"));
        }

        sealed class Player
        {
            public readonly PadSetup Setup = new();
            public long Now;
            readonly HidReading _rest;

            public Player(HidReading rest = null)
            {
                _rest = rest ?? Rest();
                Hold(_rest, 400);
            }

            public static HidReading Rest()
            {
                var r = new HidReading();
                foreach (var a in new[] { HidAxis.X, HidAxis.Y, HidAxis.Z, HidAxis.Rz }) r[a] = 0.5f;
                return r;
            }

            public PadSetup.Result Hold(HidReading r, int ms)
            {
                var result = PadSetup.Result.Nothing;
                for (var end = Now + ms; Now < end; Now += 10)
                {
                    var step = Setup.Update(r, Now);
                    if (step != PadSetup.Result.Nothing) result = step;
                }
                return result;
            }

            public PadSetup.Result Tap(Action<HidReading> change, int ms = 100)
            {
                var r = _rest.Copy();
                change(r);
                var first = Hold(r, ms);
                var second = Hold(_rest, 100);
                return first != PadSetup.Result.Nothing ? first : second;
            }

            public PadSetup.Result Button(int n, int ms = 100) => Tap(r => r.Buttons |= 1UL << n, ms);
            public PadSetup.Result Hat(int h) => Tap(r => r.Hat = h);
            public PadSetup.Result Axis(HidAxis a, float v) => Tap(r => r[a] = v);
        }

        static void Expect(PadSetup.Result expected, PadSetup.Result actual, Player p) => Check.Equal(expected, actual, "at question " + p.Setup.Index);

        /// <summary>The screen stood still for a while, and three buttons were pressed meanwhile.</summary>
        [Test] static void NothingIsLostWhenTheScreenIsBusy()
        {
            var p = new Player();
            var heard = new List<(HidReading, long)>();
            foreach (var n in new[] { 5, 3, 7 })
            {
                var r = Player.Rest(); r.Buttons = 1UL << n;
                heard.Add((r, p.Now += 40)); heard.Add((Player.Rest(), p.Now += 60));
            }
            var results = p.Setup.Update(heard, p.Now + 200).Where(r => r != PadSetup.Result.Nothing).ToList();
            Check.Equal(3, results.Count);
            Check.Equal("A=b5;B=b3;X=b7", p.Setup.Map);
        }

        [Test] static void FullRun()
        {
            var p = new Player();
            foreach (var b in new[] { 2, 1, 3, 0 }) Expect(PadSetup.Result.Learned, p.Button(b), p);
            foreach (var h in new[] { 1, 4, 8, 2 }) Expect(PadSetup.Result.Learned, p.Hat(h), p);
            foreach (var b in new[] { 4, 5, 6, 7, 8, 9, 10, 11, 12 }) Expect(PadSetup.Result.Learned, p.Button(b), p);
            Expect(PadSetup.Result.Learned, p.Axis(HidAxis.X, 1), p); Expect(PadSetup.Result.Learned, p.Axis(HidAxis.Y, 0), p);
            Expect(PadSetup.Result.Learned, p.Axis(HidAxis.Z, 1), p); Expect(PadSetup.Result.Learned, p.Axis(HidAxis.Rz, 0), p);
            Check.True(p.Setup.Finished, "finished");
            Check.Equal("A=b2;B=b1;X=b3;Y=b0;Up=h1;Down=h4;Left=h8;Right=h2;L1=b4;R1=b5;L2=b6;R2=b7;View=b8;Menu=b9;L3=b10;R3=b11;Guide=b12;LX=+X;LY=-Y;RX=+Z;RY=-Rz", p.Setup.Map);

            var r = Player.Rest(); r.Buttons = 1 << 2; r[HidAxis.Y] = 0;
            var s = PadMap.Parse(p.Setup.Map).Apply(r, 0x1FF);
            Check.Equal(PadButton.A, s.Buttons); Check.Near(1, s.LY, 1e-6);
        }

        [Test] static void ConfirmSkipsAndBackReturns()
        {
            var p = new Player();
            p.Button(0); p.Button(1);
            Expect(PadSetup.Result.Skipped, p.Button(0), p);
            Check.Equal("Y", p.Setup.Current.Target);
            Expect(PadSetup.Result.Previous, p.Button(1), p);
            Check.Equal("X", p.Setup.Current.Target);
            Expect(PadSetup.Result.Learned, p.Button(2), p);
            Expect(PadSetup.Result.AlreadyUsed, p.Button(2), p);
            Check.Equal("Y", p.Setup.Current.Target);
            Expect(PadSetup.Result.Cancelled, p.Button(1, 1300), p);
        }

        [Test] static void FirstQuestionCannotBeSkipped()
        {
            var p = new Player();
            Check.Equal(PadSetup.Result.Nothing, p.Setup.Skip());
            Check.Equal(PadSetup.Result.Cancelled, p.Setup.Previous());
        }

        [Test] static void AShortFlickerIsNoAnswer()
        {
            var p = new Player();
            p.Tap(r => r.Buttons = 1, 20);
            Check.Equal(0, p.Setup.Index);
        }

        static void SkipTo(Player p, string target) { while (p.Setup.Current.Target != target) p.Setup.Skip(); }

        [Test] static void TriggersLearnTheirTravel()
        {
            var rest = Player.Rest(); rest[HidAxis.Rx] = 0;
            var p = new Player(rest);
            p.Button(0); p.Button(1);
            SkipTo(p, "L2");
            // The button of a trigger often clicks before the trigger has moved far.
            var r = rest.Copy(); r.Buttons = 1 << 6; r[HidAxis.Rx] = 0.2f; p.Hold(r, 50);
            r = r.Copy(); r[HidAxis.Rx] = 0.9f; p.Hold(r, 50);
            p.Hold(rest, 100);
            Check.True(p.Setup.Map.EndsWith("L2=b6|Rx"), p.Setup.Map);
            Check.Equal("R2", p.Setup.Current.Target);
        }

        [Test] static void DirectionsAndLeftStickMayShareASignal()
        {
            var p = new Player();
            p.Button(0); p.Button(1);
            SkipTo(p, "Up");
            Expect(PadSetup.Result.Learned, p.Axis(HidAxis.Y, 0), p); Expect(PadSetup.Result.Learned, p.Axis(HidAxis.Y, 1), p);
            Expect(PadSetup.Result.Learned, p.Axis(HidAxis.X, 0), p); Expect(PadSetup.Result.Learned, p.Axis(HidAxis.X, 1), p);
            SkipTo(p, "LX");
            Expect(PadSetup.Result.Learned, p.Axis(HidAxis.X, 1), p); Expect(PadSetup.Result.Learned, p.Axis(HidAxis.Y, 0), p);
            Expect(PadSetup.Result.AlreadyUsed, p.Axis(HidAxis.X, 0), p);
        }

        [Test] static void EveryQuestionHasATarget()
        {
            Check.Equal(PadSetup.Steps.Length, PadSetup.Steps.Select(s => s.Target).Distinct().Count());
            foreach (var step in PadSetup.Steps) Check.True(PadMap.Parse("A=b1;" + step.Target + "=b2") != null, step.Target);
        }
    }
}
