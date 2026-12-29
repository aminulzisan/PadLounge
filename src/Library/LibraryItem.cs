using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using PadLounge.Core;

namespace PadLounge.Library
{
    internal enum ItemKind { Game, App }

    /// <summary>What PadLounge remembers about an item between scans.</summary>
    internal sealed class ItemMeta
    {
        public long LastPlayed { get; set; }
        public long PlaySeconds { get; set; }
        public bool Pinned { get; set; }
        public bool Hidden { get; set; }
        public string Kind { get; set; }      // null keeps the scanner's answer
        public string Mode { get; set; }      // null is automatic; "Desktop" or "Game" is the user's choice
    }

    internal sealed class LibraryItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Source { get; set; }
        public ItemKind ScannedKind { get; set; }
        public string Target { get; set; }
        public string Arguments { get; set; }
        public string WorkingDir { get; set; }
        public string InstallDir { get; set; }
        public string ExePath { get; set; }
        public string Aumid { get; set; }
        public string Cover { get; set; }
        public string Hero { get; set; }
        public string Logo { get; set; }
        public string IconSource { get; set; }
        public long SizeBytes { get; set; }
        public long SourceLastPlayed { get; set; }
        public long SourcePlaySeconds { get; set; }
        /// <summary>Store details; null for everything that isn't a Steam game.</summary>
        public ItemFacts Facts { get; set; }

        [ScriptIgnore] public ItemMeta Meta = new();
        [ScriptIgnore] public volatile bool Running;

        [ScriptIgnore] public ItemKind Kind => Meta.Kind == "Game" ? ItemKind.Game : Meta.Kind == "App" ? ItemKind.App : ScannedKind;
        [ScriptIgnore] public long LastPlayed => Math.Max(Meta.LastPlayed, SourceLastPlayed);
        /// <summary>Steam already counts its own hours, so take the larger figure and never add the two together.</summary>
        [ScriptIgnore] public long PlaySeconds => Math.Max(Meta.PlaySeconds, SourcePlaySeconds);
    }

    internal static class Describe
    {
        public static string LastPlayed(long unix, DateTime now)
        {
            if (unix <= 0) return "";
            var then = DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
            var days = (now.Date - then.Date).Days;
            if (days <= 0) return "Today";
            if (days == 1) return "Yesterday";
            if (days < 7) return days + " days ago";
            return then.Year == now.Year ? then.ToString("d MMMM") : then.ToString("d MMMM yyyy");
        }

        public static string PlayTime(long seconds)
        {
            if (seconds < 60) return "";
            if (seconds < 3600) return seconds / 60 + " min";
            var hours = seconds / 3600.0;
            var text = hours < 10 ? hours.ToString("0.#") : Math.Round(hours).ToString("N0");
            return text == "1" ? "1 hour" : text + " hours";
        }

        public static string Size(long bytes)
        {
            if (bytes <= 0) return "";
            var gb = bytes / 1073741824.0;
            return gb >= 1 ? gb.ToString("0.#") + " GB" : Math.Max(1, bytes / 1048576) + " MB";
        }
    }

    internal static class LibraryFilter
    {
        /// <summary>Ranks a search: 0 for no match, higher for a better one.</summary>
        public static int Score(string name, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return 0;
            query = query.Trim();
            var at = name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
            if (at == 0) return name.Length == query.Length ? 100 : 80;
            if (at > 0) return char.IsLetterOrDigit(name[at - 1]) ? 40 : 60;

            // Initials, so "gta" finds "Grand Theft Auto".
            var initials = "";
            for (int i = 0; i < name.Length; i++)
                if (char.IsLetterOrDigit(name[i]) && (i == 0 || !char.IsLetterOrDigit(name[i - 1]))) initials += name[i];
            return query.Length > 1 && initials.StartsWith(query, StringComparison.CurrentCultureIgnoreCase) ? 50 : 0;
        }

        static readonly string[] JunkWords =
        {
            "uninstall", "skinned", "readme", "read me", "release notes", "documentation", "license", "changelog", "what's new",
            "user guide", "manual", "faq", "website", "web site", "on the web", "help", "command prompt for", "powershell for",
            "native tools", "check for", "updater", "error reporter", "report a problem", "reset settings", "reset preferences", "additional tools", "about java", "debug", "sample", "tap virtual", "configuring", "configure java", "telemetry"
        };

        static readonly string[] JunkExtensions = { ".url", ".txt", ".htm", ".html", ".chm", ".pdf", ".rtf", ".bat", ".cmd", ".hlp", ".ini", ".xml", ".doc" };

        /// <summary>Drops the uninstallers, manuals and web links that installers leave in the Start menu.</summary>
        public static bool IsUsefulApp(string name, string id, string target)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) return false;
            if (id.IndexOf("://", StringComparison.Ordinal) > 0) return false;
            foreach (var extension in JunkExtensions)
                if (id.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || (target ?? "").EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var word in JunkWords)
                if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.StartsWith("Developer Command Prompt", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        static readonly string[] Couch =
        {
            "youtube", "netflix", "spotify", "prime video", "disney", "plex", "kodi", "vlc", "media player", "xbox", "steam", "discord",
            "chrome", "brave", "firefox", "edge", "opera", "file explorer", "photos", "settings", "whatsapp", "epic games", "obs"
        };

        /// <summary>First-run order for the Apps row, before there is any history to sort by.</summary>
        public static int CouchRank(string name)
        {
            for (int i = 0; i < Couch.Length; i++)
                if (name.IndexOf(Couch[i], StringComparison.OrdinalIgnoreCase) >= 0) return i;
            return Couch.Length;
        }
    }
}
