using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PadLounge.Core;

namespace PadLounge.Library
{
    /// <summary>
    /// What the store already saved on this PC about a game. PadLounge shows a card only for the parts that are filled in,
    /// so nothing here is ever guessed.
    /// </summary>
    internal sealed class ItemFacts
    {
        public int ReviewPercent { get; set; }
        public int Metacritic { get; set; }
        public string Developer { get; set; }
        public string Publisher { get; set; }
        public string Genre { get; set; }
        public long Released { get; set; }
        /// <summary>"full", "partial" or null when the store doesn't say.</summary>
        public string Controller { get; set; }
        public int AchievementsDone { get; set; }
        public int AchievementsTotal { get; set; }
        public string LatestAchievement { get; set; }
        public long LatestAchievementAt { get; set; }
        /// <summary>The fewest players have this one, of those the user has unlocked.</summary>
        public string RarestAchievement { get; set; }
        public double RarestPercent { get; set; }
        public long RecentSeconds { get; set; }
    }

    /// <summary>Reads the files the Steam client keeps for itself. Read only, no network, and any surprise means "no data".</summary>
    internal static class SteamInfo
    {
        const uint Magic = 0x07564429;

        static readonly Dictionary<string, string> Genres = new()
        {
            ["1"] = "Action", ["2"] = "Strategy", ["3"] = "RPG", ["4"] = "Casual", ["9"] = "Racing", ["18"] = "Sports", ["23"] = "Indie",
            ["25"] = "Adventure", ["28"] = "Simulation", ["29"] = "Massively multiplayer", ["37"] = "Free to play", ["70"] = "Early access",
        };

        /// <summary>Store details for the games asked about, by app id.</summary>
        public static Dictionary<string, ItemFacts> ReadStore(string file, ICollection<string> ids)
        {
            var result = new Dictionary<string, ItemFacts>();
            if (!File.Exists(file)) return result;
            try
            {
                // Steam may be writing to it, so share generously.
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                ReadStore(stream, ids, result);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is ArgumentException || ex is OverflowException)
            {
                Log.Info("Steam store details skipped: " + ex.Message);
            }
            return result;
        }

        internal static void ReadStore(Stream stream, ICollection<string> ids, Dictionary<string, ItemFacts> result)
        {
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (stream.Length < 20 || reader.ReadUInt32() != Magic) return;
            reader.ReadUInt32();
            var tableAt = reader.ReadInt64();
            if (tableAt < 16 || tableAt > stream.Length - 4) return;

            string[] names = null;
            for (long at = 16; at < tableAt - 8;)
            {
                stream.Position = at;
                var id = reader.ReadUInt32();
                if (id == 0) break;
                var size = reader.ReadUInt32();
                var next = at + 8 + size;
                if (size > 60 && next <= tableAt && ids.Contains(id.ToString()))
                {
                    names ??= ReadNames(reader, tableAt);
                    stream.Position = at + 8 + 60;
                    result[id.ToString()] = Store(ReadObject(reader, names, next, 0));
                }
                at = next;
            }
        }

        static string[] ReadNames(BinaryReader reader, long at)
        {
            reader.BaseStream.Position = at;
            var count = reader.ReadUInt32();
            if (count > 200000) throw new FormatException("unexpected name table");
            var names = new string[count];
            for (int i = 0; i < count; i++) names[i] = ReadText(reader);
            return names;
        }

        static string ReadText(BinaryReader reader)
        {
            var bytes = new List<byte>(24);
            for (byte b; (b = reader.ReadByte()) != 0;) bytes.Add(b);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        static Vdf ReadObject(BinaryReader reader, string[] names, long end, int depth)
        {
            var node = new Vdf();
            if (depth > 32) throw new FormatException("nested too deeply");
            while (reader.BaseStream.Position < end)
            {
                var type = reader.ReadByte();
                if (type == 8) break;
                var index = reader.ReadUInt32();
                var name = index < names.Length ? names[index] : throw new FormatException("unknown name");
                node.Children[name] = type switch
                {
                    0 => ReadObject(reader, names, end, depth + 1),
                    1 => new Vdf { Value = ReadText(reader) },
                    2 => new Vdf { Value = reader.ReadInt32().ToString() },
                    3 or 4 or 6 => new Vdf { Value = reader.ReadUInt32().ToString() },
                    7 or 10 => new Vdf { Value = reader.ReadUInt64().ToString() },
                    _ => throw new FormatException("unknown value type " + type),
                };
            }
            return node;
        }

        static ItemFacts Store(Vdf root)
        {
            var app = root.Children.ContainsKey("appinfo") ? root["appinfo"] : root;
            Vdf common = app["common"], extended = app["extended"];
            string Company(string type) => common["associations"].Children.Values.FirstOrDefault(a => a.Text("type") == type)?.Text("name");

            Genres.TryGetValue(common.Text("primary_genre"), out var genre);
            // "Free to play" says how it is sold, not what it is; prefer a real genre when there is one.
            if (genre == null || genre == "Free to play" || genre == "Early access")
                genre = common["genres"].Children.Values.Select(g => Genres.TryGetValue(g.Value ?? "", out var n) ? n : null)
                            .FirstOrDefault(n => n != null && n != "Free to play" && n != "Early access") ?? genre;

            var released = common.Number("original_release_date");
            return new ItemFacts
            {
                ReviewPercent = (int)MathX.Clamp(common.Number("review_percentage"), 0, 100),
                Metacritic = (int)MathX.Clamp(common.Number("metacritic_score"), 0, 100),
                Developer = Filled(extended.Text("developer")) ?? Filled(Company("developer")),
                Publisher = Filled(extended.Text("publisher")) ?? Filled(Company("publisher")),
                Genre = genre,
                Released = released > 0 ? released : common.Number("steam_release_date"),
                Controller = Filled(common.Text("controller_support")),
            };
        }

        static string Filled(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        /// <summary>Adds the achievements of whichever Steam user on this PC has unlocked the most of them.</summary>
        public static void AddAchievements(string steam, string id, ItemFacts facts)
        {
            var users = Path.Combine(steam, "userdata");
            if (!Directory.Exists(users)) return;
            foreach (var user in Directory.GetDirectories(users))
            {
                var file = Path.Combine(user, "config", "librarycache", id + ".json");
                if (!File.Exists(file)) continue;
                try { AddAchievements(Json.ReadArray(file), facts); }
                catch (Exception ex) { Log.Info($"Steam achievements for {id} skipped: {ex.Message}"); }
            }
        }

        internal static void AddAchievements(object[] sections, ItemFacts facts)
        {
            foreach (var section in (sections ?? new object[0]).OfType<System.Collections.IList>())
            {
                if (section.Count < 2 || section[0] as string != "achievements") continue;
                if (section[1] is not IDictionary<string, object> wrap || !wrap.TryGetValue("data", out var d) || d is not IDictionary<string, object> data) continue;
                int total = (int)Number(data, "nTotal"), done = (int)Number(data, "nAchieved");
                if (total <= 0 || done > total || done < facts.AchievementsDone) continue;
                facts.AchievementsTotal = total;
                facts.AchievementsDone = done;

                var unlocked = new[] { "vecHighlight", "vecAchievedHidden" }
                    .SelectMany(k => data.TryGetValue(k, out var v) && v is System.Collections.IEnumerable list && v is not string ? list.OfType<IDictionary<string, object>>() : Enumerable.Empty<IDictionary<string, object>>())
                    .Where(a => a.TryGetValue("bAchieved", out var b) && b is true && a.TryGetValue("strName", out var n) && n is string { Length: > 0 }).ToList();
                var latest = unlocked.Where(a => Number(a, "rtUnlocked") > 0).OrderByDescending(a => Number(a, "rtUnlocked")).FirstOrDefault();
                if (latest != null) { facts.LatestAchievement = (string)latest["strName"]; facts.LatestAchievementAt = (long)Number(latest, "rtUnlocked"); }
                var rarest = unlocked.Where(a => Number(a, "flAchieved") > 0).OrderBy(a => Number(a, "flAchieved")).FirstOrDefault();
                if (rarest != null) { facts.RarestAchievement = (string)rarest["strName"]; facts.RarestPercent = Number(rarest, "flAchieved"); }
            }
        }

        static double Number(IDictionary<string, object> from, string key)
        {
            if (!from.TryGetValue(key, out var v) || v == null || v is string || v is bool) return 0;
            try { return Convert.ToDouble(v); } catch (InvalidCastException) { return 0; }
        }
    }
}
