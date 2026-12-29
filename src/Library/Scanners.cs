using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using PadLounge.Core;
using Microsoft.Win32;

namespace PadLounge.Library
{
    /// <summary>
    /// One method per store. Each reads only files and registry keys that are already on this PC: nothing goes online.
    /// A store that is missing or damaged yields nothing and never stops the others.
    /// </summary>
    internal static class Scanners
    {
        public static List<LibraryItem> ScanAll()
        {
            var items = new List<LibraryItem>();
            Collect("Steam", Steam, items);
            Collect("Epic", Epic, items);
            Collect("GOG", Gog, items);
            Collect("Ubisoft", Ubisoft, items);
            var apps = new List<LibraryItem>();
            Collect("Windows apps", InstalledApps, apps);
            Collect("Xbox", () => MarkXboxGames(apps), items);
            // Games already listed by their store should not appear a second time from the Start menu.
            var known = new HashSet<string>(items.Select(i => i.Name), StringComparer.CurrentCultureIgnoreCase);
            items.AddRange(apps.Where(a => a.ScannedKind == ItemKind.App && !known.Contains(a.Name)));
            return items;
        }

        static void Collect(string store, Func<IEnumerable<LibraryItem>> scan, List<LibraryItem> into)
        {
            var before = into.Count;
            try { foreach (var item in scan()) into.Add(item); }
            catch (Exception ex) { Log.Error(store + " scan", ex); }
            Log.Info($"{store}: {into.Count - before} found");
        }

        // ---- Steam -----------------------------------------------------------------------------------------------

        static readonly HashSet<string> SteamTools = new() { "228980", "250820", "1070560", "1391110", "1628350", "1493710", "1826330", "2180100" };

        static IEnumerable<LibraryItem> Steam()
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is not string raw) yield break;
            var steam = Path.GetFullPath(raw);
            var history = SteamHistory(steam);

            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
            var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(list))
                foreach (var folder in Vdf.Parse(File.ReadAllText(list))["libraryfolders"].Children.Values)
                    if (folder.Text("path").Length > 0) libraries.Add(Path.GetFullPath(folder.Text("path")));

            var manifests = libraries.Select(l => Path.Combine(l, "steamapps")).Where(Directory.Exists).ToDictionary(a => a, a => Directory.GetFiles(a, "appmanifest_*.acf"));
            var store = SteamInfo.ReadStore(Path.Combine(steam, "appcache", "appinfo.vdf"),
                new HashSet<string>(manifests.Values.SelectMany(f => f).Select(f => Path.GetFileNameWithoutExtension(f).Substring("appmanifest_".Length))));

            foreach (var pair in manifests)
            {
                var apps = pair.Key;
                foreach (var file in pair.Value)
                {
                    var app = Vdf.Parse(File.ReadAllText(file))["AppState"];
                    string id = app.Text("appid"), name = app.Text("name");
                    if ((app.Number("StateFlags") & 4) == 0 || SteamTools.Contains(id) || name.Length == 0
                        || name.StartsWith("Proton ") || name.StartsWith("Steam Linux Runtime")) continue;
                    var files = Path.Combine(apps, "common", app.Text("installdir"));
                    if (!Directory.Exists(files)) continue;
                    var art = Path.Combine(steam, "appcache", "librarycache", id);
                    history.TryGetValue(id, out var played);
                    if (!store.TryGetValue(id, out var facts)) facts = new ItemFacts();
                    facts.RecentSeconds = played.Recent * 60;
                    SteamInfo.AddAchievements(steam, id, facts);
                    yield return new LibraryItem
                    {
                        Id = "steam:" + id, Name = name, Source = "Steam", ScannedKind = ItemKind.Game,
                        Target = "steam://rungameid/" + id,
                        InstallDir = files,
                        SizeBytes = app.Number("SizeOnDisk"),
                        SourceLastPlayed = played.Last, SourcePlaySeconds = played.Minutes * 60, Facts = facts,
                        Cover = FindArt(art, "library_600x900.jpg", "library_600x900_2x.jpg", "library_capsule.jpg", "library_header.jpg", "header.jpg"),
                        Hero = FindArt(art, "library_hero_2x.jpg", "library_hero.jpg"),
                        Logo = FindArt(art, "logo.png", "logo_2x.png"),
                    };
                }
            }
        }

        // Steam keeps art either directly in the game's cache folder or one level down in a hashed folder.
        static string FindArt(string folder, params string[] names)
        {
            if (!Directory.Exists(folder)) return null;
            foreach (var name in names)
            {
                var hit = Directory.EnumerateFiles(folder, name, SearchOption.AllDirectories).FirstOrDefault();
                if (hit != null) return hit;
            }
            return null;
        }

        static Dictionary<string, (long Last, long Minutes, long Recent)> SteamHistory(string steam)
        {
            var result = new Dictionary<string, (long, long, long)>();
            var users = Path.Combine(steam, "userdata");
            if (!Directory.Exists(users)) return result;
            foreach (var user in Directory.GetDirectories(users))
            {
                var file = Path.Combine(user, "config", "localconfig.vdf");
                if (!File.Exists(file)) continue;
                try
                {
                    var apps = Vdf.Parse(File.ReadAllText(file))["UserLocalConfigStore"]["Software"]["Valve"]["Steam"]["apps"];
                    foreach (var app in apps.Children)
                    {
                        result.TryGetValue(app.Key, out var old);
                        result[app.Key] = (Math.Max(old.Item1, app.Value.Number("LastPlayed")), Math.Max(old.Item2, app.Value.Number("Playtime")),
                            Math.Max(old.Item3, app.Value.Number("Playtime2wks")));
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is FormatException) { Log.Error("Steam history", ex); }
            }
            return result;
        }

        // ---- Epic Games ------------------------------------------------------------------------------------------

        static IEnumerable<LibraryItem> Epic() =>
            Epic(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests"));

        internal static IEnumerable<LibraryItem> Epic(string folder)
        {
            if (!Directory.Exists(folder)) yield break;
            foreach (var file in Directory.GetFiles(folder, "*.item"))
            {
                Dictionary<string, object> m;
                try { m = Json.ReadObject(file); }
                catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidOperationException) { Log.Error("Epic manifest", ex); continue; }
                string S(string name) => m.TryGetValue(name, out var v) ? v?.ToString() ?? "" : "";
                var categories = (m.TryGetValue("AppCategories", out var c) ? c as IEnumerable : null)?.Cast<object>().Select(x => x?.ToString()).ToList() ?? new List<string>();
                if (!categories.Contains("games") || categories.Contains("addons") || S("DisplayName").Length == 0) continue;
                if (S("MainGameAppName").Length > 0 && S("MainGameAppName") != S("AppName")) continue;       // downloadable content
                if (S("bIsIncompleteInstall") == "True") continue;

                var exe = Path.Combine(S("InstallLocation"), S("LaunchExecutable").Replace('/', '\\'));
                if (!File.Exists(exe)) continue;       // Epic keeps the record of games whose files were deleted
                yield return new LibraryItem
                {
                    Id = "epic:" + S("AppName"), Name = S("DisplayName"), Source = "Epic Games", ScannedKind = ItemKind.Game,
                    Target = $"com.epicgames.launcher://apps/{S("CatalogNamespace")}%3A{S("CatalogItemId")}%3A{S("AppName")}?action=launch&silent=true",
                    InstallDir = S("InstallLocation"), ExePath = exe, IconSource = exe,
                    SizeBytes = long.TryParse(S("InstallSize"), out var size) ? size : 0,
                };
            }
        }

        // ---- GOG and Ubisoft -------------------------------------------------------------------------------------

        static IEnumerable<LibraryItem> Gog()
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            if (root == null) yield break;
            foreach (var id in root.GetSubKeyNames())
            {
                using var g = root.OpenSubKey(id);
                string S(string name) => g?.GetValue(name) as string ?? "";
                if (S("dependsOn").Length > 0 || !File.Exists(S("exe"))) continue;
                yield return new LibraryItem
                {
                    Id = "gog:" + id, Name = S("gameName"), Source = "GOG", ScannedKind = ItemKind.Game,
                    Target = S("exe"), Arguments = S("launchParam"), WorkingDir = S("workingDir"),
                    InstallDir = S("path"), ExePath = S("exe"), IconSource = S("exe"),
                };
            }
        }

        static IEnumerable<LibraryItem> Ubisoft()
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
            if (root == null) yield break;
            foreach (var id in root.GetSubKeyNames())
            {
                using var g = root.OpenSubKey(id);
                var folder = (g?.GetValue("InstallDir") as string ?? "").Replace('/', '\\').TrimEnd('\\');
                if (!Directory.Exists(folder)) continue;
                yield return new LibraryItem
                {
                    Id = "ubisoft:" + id, Name = Path.GetFileName(folder), Source = "Ubisoft", ScannedKind = ItemKind.Game,
                    Target = $"uplay://launch/{id}/0", InstallDir = folder,
                    IconSource = Directory.EnumerateFiles(folder, "*.exe").OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault(),
                };
            }
        }

        // ---- Windows apps and Xbox -------------------------------------------------------------------------------

        /// <summary>Everything in the Start menu's app list, both classic and Microsoft Store apps.</summary>
        static IEnumerable<LibraryItem> InstalledApps()
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            dynamic shell = Activator.CreateInstance(type);
            var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            try
            {
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic entry in folder.Items())
                {
                    string name = entry.Name, id = entry.Path, target = "", package = "";
                    try
                    {
                        target = entry.ExtendedProperty("System.Link.TargetParsingPath") as string ?? "";
                        if (target.Length == 0) package = entry.ExtendedProperty("System.AppUserModel.PackageInstallPath") as string ?? "";
                    }
                    catch (COMException) { }
                    if (!LibraryFilter.IsUsefulApp(name, id, target) || !seen.Add(name)) continue;
                    yield return new LibraryItem
                    {
                        Id = "app:" + id, Name = name, Source = "Windows", ScannedKind = ItemKind.App,
                        Target = "explorer.exe", Arguments = "shell:AppsFolder\\" + id, Aumid = id,
                        ExePath = target, InstallDir = package, IconSource = "shell:AppsFolder\\" + id,
                    };
                }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        /// <summary>Finds Game Pass and Microsoft Store games among the installed apps by their game manifest.</summary>
        static IEnumerable<LibraryItem> MarkXboxGames(List<LibraryItem> apps)
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var root = Path.Combine(drive.RootDirectory.FullName, "XboxGames");
                if (!Directory.Exists(root)) continue;
                foreach (var game in Directory.GetDirectories(root))
                {
                    var content = Path.Combine(game, "Content");
                    var config = Path.Combine(content, "MicrosoftGame.config");
                    if (!File.Exists(config)) continue;
                    var xml = XDocument.Load(config).Root;
                    var identity = xml.Element("Identity")?.Attribute("Name")?.Value;
                    var visuals = xml.Element("ShellVisuals");
                    if (string.IsNullOrEmpty(identity)) continue;
                    var app = apps.FirstOrDefault(a => a.Aumid.StartsWith(identity + "_", StringComparison.OrdinalIgnoreCase));
                    if (app == null) continue;
                    string Art(string attribute)
                    {
                        var relative = visuals?.Attribute(attribute)?.Value;
                        var path = string.IsNullOrEmpty(relative) ? null : Path.Combine(content, relative);
                        return path != null && File.Exists(path) ? path : null;
                    }
                    app.ScannedKind = ItemKind.Game;
                    app.Source = "Xbox";
                    app.InstallDir = game;
                    app.Cover = Art("Square480x480Logo") ?? Art("StoreLogo");
                    app.Hero = Art("SplashScreenImage");
                    yield return app;
                }
            }
        }
    }
}
