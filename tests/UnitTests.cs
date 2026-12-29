using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Input;
using PadLounge.Control;
using PadLounge.Core;
using PadLounge.Input;
using PadLounge.Library;
using PadLounge.UI;

namespace PadLounge.Tests
{
    /// <summary>Presses, holds and repeats, driven with a made-up clock.</summary>
    internal static class PadTrackerTests
    {
        static string Run(PadTracker tracker, params (long At, PadState State)[] steps)
        {
            var events = new List<PadEvent>();
            foreach (var (at, state) in steps) tracker.Update(state, at, events);
            return string.Join(", ", events);
        }

        static PadState Hold(PadButton b) => new() { Buttons = b };

        [Test] static void PressAndRelease() =>
            Check.Equal("Press A, Release A", Run(new PadTracker(), (0, Hold(PadButton.A)), (50, Hold(PadButton.A)), (90, Hold(0))));

        [Test] static void ConfirmNeverRepeats() =>
            Check.Equal("Press A", Run(new PadTracker(), (0, Hold(PadButton.A)), (500, Hold(PadButton.A)), (5000, Hold(PadButton.A))));

        [Test] static void DirectionRepeatsAfterDelay()
        {
            Check.Equal("Press Down", Run(new PadTracker(), (0, Hold(PadButton.Down)), (PadTracker.RepeatDelayMs - 1, Hold(PadButton.Down))));
            Check.Equal("Press Down, Repeat Down", Run(new PadTracker(), (0, Hold(PadButton.Down)), (PadTracker.RepeatDelayMs, Hold(PadButton.Down))));
        }

        [Test] static void RepeatSpeedsUpToItsLimit()
        {
            var tracker = new PadTracker();
            var events = new List<PadEvent>();
            var times = new List<long>();
            for (long now = 0; now < 4000; now += 4)
            {
                var before = events.Count;
                tracker.Update(Hold(PadButton.Right), now, events);
                if (events.Count > before) times.Add(now);
            }
            var gaps = times.Zip(times.Skip(1), (a, b) => b - a).Skip(1).ToList();
            Check.True(gaps.First() > gaps.Last(), "repeats should get faster");
            Check.Near(PadTracker.RepeatFastMs, gaps.Last(), 4, "fastest repeat");
        }

        [Test] static void StickWorksAsDirectionPad() =>
            Check.Equal("Press StickUp, Release StickUp", Run(new PadTracker(), (0, new PadState { LY = 0.9f }), (50, new PadState { LY = 0.05f })));

        [Test] static void StickDriftDoesNothing() =>
            Check.Equal("", Run(new PadTracker(), (0, new PadState { LX = 0.2f, LY = -0.15f }), (900, new PadState { LX = 0.22f })));

        [Test] static void TriggerDoesNotFlickerAtItsEdge() =>
            Check.Equal("Press R2, Release R2", Run(new PadTracker(),
                (0, new PadState { R2 = 0.55f }), (10, new PadState { R2 = 0.45f }), (20, new PadState { R2 = 0.52f }), (30, new PadState { R2 = 0.3f })));

        [Test] static void GuideTap() =>
            Check.Equal("GuideTap None", Run(new PadTracker(), (0, Hold(PadButton.Guide)), (120, Hold(0))));

        [Test] static void GuideHoldFiresOnceAndIsNotAlsoATap() =>
            Check.Equal("GuideHold None", Run(new PadTracker(), (0, Hold(PadButton.Guide)), (PadTracker.GuideHoldMs, Hold(PadButton.Guide)), (900, Hold(PadButton.Guide)), (950, Hold(0))));

        [Test] static void ViewAloneStillWorks() =>
            Check.Equal("Press View, Release View", Run(new PadTracker(), (0, Hold(PadButton.View)), (80, Hold(0))));

        [Test] static void ViewAndMenuTogetherActAsGuide() =>
            Check.Equal("GuideTap None", Run(new PadTracker(),
                (0, Hold(PadButton.View)), (30, Hold(PadButton.View | PadButton.Menu)), (150, Hold(PadButton.Menu)), (170, Hold(0))));

        [Test] static void ChordCanBeTurnedOff()
        {
            var events = Run(new PadTracker { ChordEnabled = false }, (0, Hold(PadButton.View | PadButton.Menu)), (150, Hold(0)));
            Check.True(!events.Contains("Guide"), "got " + events);
            Check.True(events.Contains("Press View") && events.Contains("Press Menu"), "got " + events);
        }

        [Test] static void DisconnectReleasesWhatWasHeld()
        {
            var tracker = new PadTracker();
            var events = new List<PadEvent>();
            tracker.Update(new PadState { Buttons = PadButton.A, R2 = 1 }, 0, events);
            events.Clear();
            tracker.Reset(events);
            Check.Equal("Release A,Release R2", string.Join(",", events.Select(e => e.ToString()).OrderBy(e => e)));
        }
    }

    internal static class ControllerFormatTests
    {
        [Test] static void XboxButtonsAndAxes()
        {
            var s = XInputPad.Convert(0x1000 | 0x0400 | 0x0001, 255, 0, 32767, -32768, 0, 0);
            Check.Equal(PadButton.A | PadButton.Guide | PadButton.Up, s.Buttons);
            Check.Near(1, s.LX, 1e-6); Check.Near(-1, s.LY, 1e-6); Check.Near(1, s.L2, 1e-6); Check.Near(0, s.R2, 1e-6);
        }

        static byte[] Report(int length, byte id, int offset, params byte[] data)
        {
            var r = new byte[length];
            r[0] = id;
            data.CopyTo(r, offset);
            return r;
        }

        [Test] static void DualSenseOverUsb()
        {
            // Left stick right, right stick up, L2 full; cross and d-pad left; L1; PS button.
            var r = Report(64, 0x01, 1, 255, 128, 128, 0, 255, 0, 0, 0x20 | 6, 0x01, 0x01);
            r[33] = 0x80;                    // no finger on the touchpad
            r[53] = 0x08;                    // 80% and on battery
            var s = new PadState();
            Check.True(SonyReport.TryParse(r, 64, SonyKind.DualSense, true, false, ref s), "should parse");
            Check.Equal(PadButton.A | PadButton.Left | PadButton.L1 | PadButton.Guide, s.Buttons);
            Check.Near(1, s.LX, 0.01); Check.Near(1, s.RY, 0.02); Check.Near(1, s.L2, 0.001);
            Check.Equal(false, s.TouchActive); Check.Equal(85, s.Battery); Check.Equal(false, s.Charging);
        }

        [Test] static void DualSenseOverBluetooth()
        {
            var r = Report(78, 0x31, 2, 128, 128, 128, 128, 0, 255, 0, 0x80 | 8, 0x20, 0x02);
            r[34] = 0x05; r[35] = 0x34; r[36] = 0x12; r[37] = 0x20;
            r[54] = 0x25;
            var s = new PadState();
            Check.True(SonyReport.TryParse(r, 78, SonyKind.DualSense, true, true, ref s), "should parse");
            Check.Equal(PadButton.Y | PadButton.Menu | PadButton.Touch, s.Buttons);
            Check.Equal(true, s.TouchActive); Check.Equal(0x234, s.TouchX); Check.Equal(0x201, s.TouchY); Check.Equal(100, s.Battery);
        }

        [Test] static void DualShockUsbAndShortBluetooth()
        {
            var s = new PadState();
            var usb = Report(64, 0x01, 1, 128, 255, 128, 128, 0x40 | 8, 0x02, 0, 0, 255);
            usb[30] = 0x10 | 11; usb[35] = 0x80;
            Check.True(SonyReport.TryParse(usb, 64, SonyKind.DualShock4, true, false, ref s), "usb should parse");
            Check.Equal(PadButton.B | PadButton.R1, s.Buttons);
            Check.Near(-1, s.LY, 0.01); Check.Near(1, s.R2, 0.001); Check.Equal(100, s.Battery); Check.Equal(true, s.Charging);

            var bluetooth = Report(78, 0x01, 1, 128, 128, 128, 128, 0x10 | 8, 0, 0, 0, 0);
            Check.True(SonyReport.TryParse(bluetooth, 78, SonyKind.DualShock4, true, true, ref s), "short report should parse");
            Check.Equal(PadButton.X, s.Buttons); Check.Equal(-1, s.Battery); Check.Equal(false, s.TouchActive);
        }

        [Test] static void BrokenReportsAreRefused()
        {
            var s = new PadState();
            Check.True(!SonyReport.TryParse(new byte[4], 4, SonyKind.DualSense, true, false, ref s), "too short");
            Check.True(!SonyReport.TryParse(Report(64, 0x7F, 1), 64, SonyKind.DualSense, true, false, ref s), "unknown report");
        }

        [Test] static void DeadZoneStartsAtZeroAndReachesFull()
        {
            float x = 0.1f, y = 0.05f;
            Sticks.ApplyDeadZone(ref x, ref y, 0.14f);
            Check.Equal(0f, x); Check.Equal(0f, y);
            x = 0.15f; y = 0;
            Sticks.ApplyDeadZone(ref x, ref y, 0.14f);
            Check.True(x > 0 && x < 0.03f, "should start gently, got " + x);
            x = 0.7f; y = 0.7f;
            Sticks.ApplyDeadZone(ref x, ref y, 0.14f);
            Check.Near(1, Math.Sqrt(x * x + y * y), 0.001, "diagonal length");
        }
    }

    internal static class WindowTests
    {
        static readonly Native.RECT Work = new(0, 0, 1920, 1040);

        [Test] static void SnapAreasCoverTheScreen()
        {
            Check.Equal(960, SnapLogic.Area(SnapZone.Left, Work).Width);
            Check.Equal(960, SnapLogic.Area(SnapZone.BottomRight, Work).Left);
            Check.Equal(520, SnapLogic.Area(SnapZone.BottomRight, Work).Top);
            Check.Equal(1920, SnapLogic.Area(SnapZone.Maximized, Work).Width);
        }

        [Test] static void SnapHalvesMeetOnOddWidths()
        {
            var odd = new Native.RECT(-1367, 5, 0, 768);
            Check.Equal(SnapLogic.Area(SnapZone.Left, odd).Right, SnapLogic.Area(SnapZone.Right, odd).Left);
            Check.Equal(SnapLogic.Area(SnapZone.TopLeft, odd).Bottom, SnapLogic.Area(SnapZone.BottomLeft, odd).Top);
        }

        [Test] static void EveryZoneCanBeReachedAndLeft()
        {
            var seen = new HashSet<SnapZone> { SnapZone.None };
            var queue = new Queue<SnapZone>(seen);
            while (queue.Count > 0)
            {
                var from = queue.Dequeue();
                foreach (Direction d in Enum.GetValues(typeof(Direction)))
                    if (seen.Add(SnapLogic.Next(from, d))) queue.Enqueue(SnapLogic.Next(from, d));
            }
            foreach (SnapZone zone in Enum.GetValues(typeof(SnapZone))) Check.True(seen.Contains(zone), zone + " cannot be reached");
        }
    }

    internal static class LibraryTests
    {
        [Test] static void SteamFilesParse()
        {
            var v = Vdf.Parse("\"libraryfolders\"\n{\n \"0\"\n {\n  \"path\"  \"C:\\\\Games\\\\Steam\" // main\n  \"apps\" { \"440\" \"123\" }\n }\n}");
            Check.Equal("C:\\Games\\Steam", v["LibraryFolders"]["0"].Text("path"));
            Check.Equal(123L, v["libraryfolders"]["0"]["apps"].Number("440"));
            Check.Equal("", v["nothing"]["here"].Text("at all"));
        }

        // One app with a review score, a company list and a number, laid out the way the Steam client writes it.
        static byte[] StoreFile(uint magic = 0x07564429, byte unknownType = 0)
        {
            string[] names = { "appinfo", "common", "review_percentage", "associations", "0", "type", "name", "primary_genre", "genres", "1", "controller_support", "extended", "publisher" };
            uint N(string s) => (uint)Array.IndexOf(names, s);
            var body = new MemoryStream();
            var w = new BinaryWriter(body);
            void Open(string n) { w.Write((byte)0); w.Write(N(n)); }
            void Text(string n, string v) { w.Write((byte)1); w.Write(N(n)); w.Write(System.Text.Encoding.UTF8.GetBytes(v)); w.Write((byte)0); }
            void Int(string n, int v) { w.Write((byte)2); w.Write(N(n)); w.Write(v); }
            void Close() => w.Write((byte)8);
            w.Write(new byte[60]);
            Open("appinfo"); Open("common");
            Int("review_percentage", 91); Text("controller_support", "full"); Int("primary_genre", 37);
            Open("genres"); Int("0", 37); Int("1", 25); Close();
            Open("associations"); Open("0"); Text("type", "developer"); Text("name", "Käse Games"); Close(); Close();
            if (unknownType != 0) { w.Write(unknownType); w.Write(0u); }
            Close(); Open("extended"); Text("publisher", "Big Co"); Close(); Close(); Close();

            var file = new MemoryStream();
            var f = new BinaryWriter(file);
            f.Write(magic); f.Write(1u); f.Write(0L);
            foreach (var id in new uint[] { 10, 20 }) { f.Write(id); f.Write((uint)body.Length); f.Write(body.ToArray()); }
            f.Write(0u);
            f.Write(new byte[8]);
            var table = file.Position;
            f.Write((uint)names.Length);
            foreach (var n in names) { f.Write(System.Text.Encoding.UTF8.GetBytes(n)); f.Write((byte)0); }
            file.Position = 8;
            f.Write(table);
            return file.ToArray();
        }

        static Dictionary<string, ItemFacts> ReadStore(byte[] file, params string[] ids)
        {
            var into = new Dictionary<string, ItemFacts>();
            SteamInfo.ReadStore(new MemoryStream(file), ids, into);
            return into;
        }

        [Test] static void SteamStoreDetailsAreRead()
        {
            var found = ReadStore(StoreFile(), "20", "999");
            Check.Equal(1, found.Count);
            var facts = found["20"];
            Check.Equal(91, facts.ReviewPercent);
            Check.Equal("Käse Games", facts.Developer);
            Check.Equal("Big Co", facts.Publisher);
            Check.Equal("Adventure", facts.Genre);
            Check.Equal("full", facts.Controller);
            Check.Equal(0, facts.Metacritic);
        }

        [Test] static void UnknownSteamStoreFilesAreSkipped()
        {
            Check.Equal(0, ReadStore(StoreFile(0x07564428), "10").Count);
            Check.Equal(0, ReadStore(new byte[6], "10").Count);
            var path = Path.GetTempFileName();
            try
            {
                foreach (var bad in new[] { StoreFile(unknownType: 99), StoreFile().Take(150).ToArray(), new byte[40] })
                {
                    File.WriteAllBytes(path, bad);
                    Check.Equal(0, SteamInfo.ReadStore(path, new[] { "10" }).Count);
                }
            }
            finally { File.Delete(path); }
        }

        [Test] static void AchievementsAreCounted()
        {
            object Achievement(string name, bool done, int at, double share) =>
                new Dictionary<string, object> { ["strName"] = name, ["bAchieved"] = done, ["rtUnlocked"] = at, ["flAchieved"] = share };
            object[] Section(int done, int total, params object[] list) => new object[]
            {
                new object[] { "badge", new Dictionary<string, object>() },
                new object[] { "achievements", new Dictionary<string, object> { ["data"] = new Dictionary<string, object> { ["nAchieved"] = done, ["nTotal"] = total, ["vecHighlight"] = list } } },
            };
            var facts = new ItemFacts();
            SteamInfo.AddAchievements(Section(2, 5, Achievement("First", true, 100, 80.5), Achievement("Hard one", true, 50, 3.2), Achievement("Later", false, 0, 1)), facts);
            Check.Equal("2/5 First Hard one", $"{facts.AchievementsDone}/{facts.AchievementsTotal} {facts.LatestAchievement} {facts.RarestAchievement}");

            var none = new ItemFacts();
            SteamInfo.AddAchievements(Section(0, 0), none);
            SteamInfo.AddAchievements(new object[] { "junk", new object[] { "achievements" }, new object[] { "achievements", 5 } }, none);
            SteamInfo.AddAchievements(null, none);
            Check.Equal(0, none.AchievementsTotal);
        }

        [Test] static void DamagedSteamFilesDoNotCrash()
        {
            foreach (var text in new[] { "", "\"a\"", "\"a\" {", "}", "\"a\" { \"b\" \"unfinished", "{{{{" }) Vdf.Parse(text);
        }

        [Test] static void SearchRanksTheBestMatchFirst()
        {
            var names = new[] { "Battlefront", "The Forest", "Forza Horizon 5", "For Honor", "Grand Theft Auto V" };
            Check.Equal("Forza Horizon 5", names.OrderByDescending(n => LibraryFilter.Score(n, "forz")).First());
            Check.True(LibraryFilter.Score("Grand Theft Auto V", "gta") > 0, "initials should match");
            Check.Equal(0, LibraryFilter.Score("Grand Theft Auto V", "zelda"));
            Check.True(LibraryFilter.Score("The Forest", "forest") > LibraryFilter.Score("Reforested", "forest"), "whole words come first");
        }

        [Test] static void LeftoverShortcutsAreHidden()
        {
            Check.True(!LibraryFilter.IsUsefulApp("Uninstall Thing", "x", null), "uninstaller");
            Check.True(!LibraryFilter.IsUsefulApp("Thing Web Page", "https://example.com", null), "link");
            Check.True(!LibraryFilter.IsUsefulApp("Notes", "x", "C:\\a\\readme.TXT"), "text file");
            Check.True(LibraryFilter.IsUsefulApp("VLC media player", "vlc", "C:\\vlc.exe"), "real app");
        }

        [Test] static void FolderCheckNeedsAWholeFolderName()
        {
            Check.True(LibraryService.IsInside("C:\\Games\\Doom\\doom.exe", "c:\\games\\doom"), "inside");
            Check.True(!LibraryService.IsInside("C:\\Games\\Doom Eternal\\doom.exe", "C:\\Games\\Doom"), "similar name");
            Check.True(!LibraryService.IsInside("C:\\Games\\Doom", "C:\\Games\\Doom"), "the folder itself");
        }

        [Test] static void DescriptionsReadNaturally()
        {
            var now = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Local);
            long At(DateTime t) => new DateTimeOffset(t).ToUnixTimeSeconds();
            Check.Equal("", Describe.LastPlayed(0, now));
            Check.Equal("Today", Describe.LastPlayed(At(now.AddHours(-11)), now));
            Check.Equal("Yesterday", Describe.LastPlayed(At(now.AddHours(-13)), now));
            Check.Equal("3 days ago", Describe.LastPlayed(At(now.AddDays(-3)), now));
            Check.True(Describe.LastPlayed(At(now.AddYears(-1)), now).EndsWith("2025"), "older years are named");
            Check.Equal("", Describe.PlayTime(20)); Check.Equal("45 min", Describe.PlayTime(2700)); Check.Equal("1 hour", Describe.PlayTime(3600));
            Check.Equal("12 hours", Describe.PlayTime(43200)); Check.Equal("512 MB", Describe.Size(512L << 20)); Check.Equal("2 GB", Describe.Size(2L << 30));
        }

        [Test] static void InitialsForMissingPictures()
        {
            Check.Equal("OS", Tile.Initials("Out of Sight"));
            Check.True(Tile.Initials("Doom").Length > 0, "one word");
            Tile.Initials(""); Tile.Initials(" - ");
        }

        [Test] static void IconsAreCroppedToWhatIsDrawn()
        {
            const int n = 16;
            var bits = new byte[n * n * 4];
            for (int y = 4; y < 10; y++) for (int x = 5; x < 12; x++) bits[(y * n + x) * 4 + 3] = 255;
            var box = ArtService.VisibleBounds(bits, n, n);
            Check.True(box.X <= 5 && box.Y <= 4 && box.X + box.Width >= 12 && box.Y + box.Height >= 10, "must keep the drawing, got " + box);
            Check.True(box.Width < n, "must crop, got " + box);
            Check.True(ArtService.VisibleBounds(new byte[n * n * 4], n, n).IsEmpty, "nothing drawn");
        }
    }

    internal static class KeyboardTests
    {
        static IEnumerable<(string Name, KeyDef[][] Rows)> All() =>
            from KeyPage page in Enum.GetValues(typeof(KeyPage))
            from layout in KeyboardLayout.Names
            from shortcuts in new[] { true, false }
            select ($"{page}/{layout}/{shortcuts}", KeyboardLayout.Rows(page, layout, shortcuts));

        [Test] static void EveryRowIsTwelveUnitsWide()
        {
            foreach (var (name, rows) in All())
                for (int i = 0; i < rows.Length; i++) Check.Near(KeyboardLayout.Units, rows[i].Sum(k => k.Width), 1e-6, $"{name} row {i}");
        }

        [Test] static void EveryLetterAndDigitCanBeTyped()
        {
            foreach (var layout in KeyboardLayout.Names)
            {
                var typed = string.Concat(KeyboardLayout.Rows(KeyPage.Letters, layout, true).SelectMany(r => r).Select(k => k.Text));
                foreach (var c in "abcdefghijklmnopqrstuvwxyz0123456789") Check.True(typed.IndexOf(c.ToString(), StringComparison.Ordinal) >= 0, $"{layout} has no {c}");
            }
        }

        [Test] static void EverySymbolOnAKeyboardCanBeTyped()
        {
            var typed = string.Concat(All().Where(p => p.Name.EndsWith("QWERTY/True")).SelectMany(p => p.Rows).SelectMany(r => r).Where(k => k.Kind != KeyKind.Command).Select(k => k.Text));
            foreach (var c in "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~") Check.True(typed.IndexOf(c) >= 0, "no key types " + c);
        }

        [Test] static void EveryKeyCanBeReached()
        {
            foreach (var (name, rows) in All())
            {
                var seen = new HashSet<(int, int)>();
                for (int start = 0; start < rows.Length; start++)
                {
                    int row = start, column = 0; double x = 0;
                    for (int i = 0; i < rows[start].Length; i++) { KeyboardLayout.Move(rows, ref row, ref column, ref x, 1, 0); seen.Add((row, column)); }
                }
                Check.Equal(rows.Sum(r => r.Length), seen.Count, name);
            }
        }

        [Test] static void UpAndBackDownReturnsToTheSameKey()
        {
            foreach (var (name, rows) in All())
                for (int r = 0; r < rows.Length; r++)
                    for (int c = 0; c < rows[r].Length; c++)
                    {
                        int row = r, column = c; var x = KeyboardLayout.Middle(rows[r], c);
                        KeyboardLayout.Move(rows, ref row, ref column, ref x, 0, 1);
                        KeyboardLayout.Move(rows, ref row, ref column, ref x, 0, -1);
                        Check.Equal((r, c), (row, column), name);
                    }
        }
    }

    internal static class SettingsTests
    {
        static T InFolder<T>(Func<string, T> work)
        {
            var folder = Path.Combine(Path.GetTempPath(), "padlounge-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try { return work(folder); } finally { Directory.Delete(folder, true); }
        }

        [Test] static void SettingsSurviveARestart() => InFolder(folder =>
        {
            var s = Settings.Load(folder);
            s.CursorSpeed = 8;
            s.SetAction(PadButton.Y, PadAction.None);
            s.SetModeFor("C:\\Games\\X.exe", "Game");
            s.Save();
            var again = Settings.Load(folder);
            Check.Equal(8, (int)again.CursorSpeed); Check.Equal(PadAction.None, again.ActionFor(PadButton.Y)); Check.Equal("Game", again.ModeFor("c:\\games\\x.EXE"));
            return 0;
        });

        [Test] static void DamagedSettingsFallBackToDefaults() => InFolder(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{ \"CursorSpeed\": 99, \"Buttons\": ");
            Check.Equal(new Settings().CursorSpeed, Settings.Load(folder).CursorSpeed);
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{ \"CursorSpeed\": 99, \"Buttons\": null }");
            var s = Settings.Load(folder);
            Check.Equal(10, (int)s.CursorSpeed); Check.True(s.Buttons != null, "buttons");
            return 0;
        });

        [Test] static void EpicGamesWithoutTheirFilesAreLeftOut() => InFolder(folder =>
        {
            void Manifest(string name, string exe) => Json.Write(Path.Combine(folder, name + ".item"), new Dictionary<string, object>
            {
                ["AppName"] = name, ["DisplayName"] = name, ["AppCategories"] = new[] { "public", "games" }, ["InstallLocation"] = folder, ["LaunchExecutable"] = exe,
            });
            File.WriteAllText(Path.Combine(folder, "here.exe"), "");
            Manifest("Installed", "here.exe"); Manifest("Deleted", "gone.exe");
            Check.Equal("Installed", string.Join(",", Scanners.Epic(folder).Select(i => i.Name)));
            return 0;
        });

        [Test] static void ChoosingTheDefaultActionStoresNothing()
        {
            var s = new Settings();
            s.SetAction(PadButton.A, PadAction.None);
            Check.Equal(PadAction.None, s.ActionFor(PadButton.A));
            s.SetAction(PadButton.A, ButtonMap.Default(PadButton.A));
            Check.Equal(0, s.Buttons.Count);
        }

        /// <summary>Windows checks the size and layout of the structure. This one moves nothing and presses nothing.</summary>
        [Test] static void WindowsAcceptsOurInput() => Check.Equal(1u, Native.SendInput(1, new[] { new Native.INPUT { U = new Native.INPUTUNION { Mouse = new Native.MOUSEINPUT { Flags = 1 } } } }, Injector.InputSize));

        [Test] static void EveryActionHasALabel()
        {
            foreach (PadAction a in Enum.GetValues(typeof(PadAction))) Check.True(!string.IsNullOrWhiteSpace(ButtonMap.Label(a)), a + " has no label");
        }

        [Test] static void KeyboardWorksInOwnWindowsToo()
        {
            Check.Equal(PadButton.A, KeyMap.ToPad(Key.Enter)); Check.Equal(PadButton.B, KeyMap.ToPad(Key.Escape)); Check.Equal(PadButton.None, KeyMap.ToPad(Key.Q));
        }
    }
}
