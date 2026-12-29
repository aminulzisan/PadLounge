using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using PadLounge.Control;
using PadLounge.Core;

namespace PadLounge.Library
{
    /// <summary>The list of games and apps, what you have done with them, and which ones are running.</summary>
    internal sealed class LibraryService : IDisposable
    {
        readonly string _cachePath, _metaPath, _customPath;
        readonly object _gate = new();
        readonly Dictionary<string, ItemMeta> _meta;
        readonly List<LibraryItem> _custom;
        List<LibraryItem> _items = new();
        Dictionary<string, LibraryItem> _byExe = new(StringComparer.OrdinalIgnoreCase);
        List<LibraryItem> _byFolder = new();
        readonly HashSet<string> _sessions = new();
        Timer _watch;
        readonly bool _savedOnly;
        int _watching, _scanning;
        long _lastWatch, _lastSave;

        /// <summary>The list changed. May be raised on any thread.</summary>
        public event Action Changed;
        /// <summary>A scan finished. Raised on the scan thread.</summary>
        public event Action Scanned;
        /// <summary>An item started or stopped running.</summary>
        public event Action<LibraryItem, bool> RunningChanged;
        public bool Scanning => _scanning != 0;

        public LibraryService(string dataDir, bool savedOnly = false)
        {
            _savedOnly = savedOnly;
            _cachePath = Path.Combine(dataDir, "library-cache.json");
            _metaPath = Path.Combine(dataDir, "library.json");
            _customPath = Path.Combine(dataDir, "my-items.json");
            _meta = Json.Read<Dictionary<string, ItemMeta>>(_metaPath) ?? new Dictionary<string, ItemMeta>();
            _custom = Json.Read<List<LibraryItem>>(_customPath) ?? new List<LibraryItem>();
            // Show the last known library straight away; the scan refreshes it a moment later.
            Adopt(Json.Read<List<LibraryItem>>(_cachePath) ?? new List<LibraryItem>());
        }

        public void Start()
        {
            Rescan();
            _lastWatch = Clock.Ms;
            _watch = new Timer(_ => Watch(), null, 1500, 2000);
        }

        public void Rescan()
        {
            if (Interlocked.Exchange(ref _scanning, 1) == 1) return;
            var worker = new Thread(() =>
            {
                try
                {
                    if (_savedOnly) return;
                    var found = Scanners.ScanAll();
                    Json.Write(_cachePath, found);
                    Adopt(found);
                }
                catch (Exception ex) { Log.Error("Library scan", ex); }
                finally { Interlocked.Exchange(ref _scanning, 0); Changed?.Invoke(); Scanned?.Invoke(); }
            })
            { IsBackground = true, Name = "Library scan" };
            worker.SetApartmentState(ApartmentState.STA);        // the Windows shell's app list needs it
            worker.Start();
        }

        void Adopt(List<LibraryItem> scanned)
        {
            lock (_gate)
            {
                var running = new HashSet<string>(_items.Where(i => i.Running).Select(i => i.Id));
                _items = scanned.Concat(_custom).GroupBy(i => i.Id).Select(g => g.First()).ToList();
                foreach (var item in _items)
                {
                    if (!_meta.TryGetValue(item.Id, out var meta)) _meta[item.Id] = meta = new ItemMeta();
                    item.Meta = meta;
                    item.Running = running.Contains(item.Id);
                }
                Index();
            }
        }

        void Index()
        {
            _byExe = new Dictionary<string, LibraryItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _items) if (!string.IsNullOrEmpty(item.ExePath) && !_byExe.ContainsKey(item.ExePath)) _byExe[item.ExePath] = item;
            _byFolder = _items.Where(i => !string.IsNullOrEmpty(i.InstallDir) && i.InstallDir.Length > 3).OrderByDescending(i => i.InstallDir.Length).ToList();
        }

        // ---- Lists -----------------------------------------------------------------------------------------------

        List<LibraryItem> Snapshot(Func<LibraryItem, bool> where) { lock (_gate) return _items.Where(where).ToList(); }

        public List<LibraryItem> All(ItemKind kind) =>
            Snapshot(i => i.Kind == kind && !i.Meta.Hidden).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        public List<LibraryItem> Hidden() => Snapshot(i => i.Meta.Hidden).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        /// <summary>The home row: running first, then pinned, then most recently used.</summary>
        public List<LibraryItem> HomeRow(ItemKind kind, int max) =>
            Snapshot(i => i.Kind == kind && !i.Meta.Hidden)
                .OrderByDescending(i => i.Running)
                .ThenByDescending(i => i.Meta.Pinned)
                .ThenByDescending(i => i.LastPlayed)
                .ThenBy(i => kind == ItemKind.App ? LibraryFilter.CouchRank(i.Name) : 0)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(max).ToList();

        public List<LibraryItem> Search(string query, int max) =>
            Snapshot(i => !i.Meta.Hidden)
                .Select(i => (Item: i, Score: LibraryFilter.Score(i.Name, query)))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score).ThenBy(x => x.Item.Kind).ThenByDescending(x => x.Item.LastPlayed).ThenBy(x => x.Item.Name.Length)
                .Take(max).Select(x => x.Item).ToList();

        // ---- Changes ---------------------------------------------------------------------------------------------

        public void Update(LibraryItem item, Action<ItemMeta> change)
        {
            lock (_gate) { change(item.Meta); SaveMeta(); }
            Changed?.Invoke();
        }

        void SaveMeta()
        {
            _lastSave = Clock.Ms;
            Json.Write(_metaPath, _meta.Where(m => m.Value.LastPlayed > 0 || m.Value.PlaySeconds > 0 || m.Value.Pinned || m.Value.Hidden || m.Value.Kind != null || m.Value.Mode != null)
                .ToDictionary(m => m.Key, m => m.Value));
        }

        /// <summary>Adds a program the scanners cannot find, such as a standalone game.</summary>
        public LibraryItem AddCustom(string exe, ItemKind kind)
        {
            var version = FileVersionInfo.GetVersionInfo(exe);
            var name = string.IsNullOrWhiteSpace(version.FileDescription) ? Path.GetFileNameWithoutExtension(exe) : version.FileDescription.Trim();
            var item = new LibraryItem
            {
                Id = "mine:" + exe.ToLowerInvariant(), Name = name, Source = "Added by you", ScannedKind = kind,
                Target = exe, WorkingDir = Path.GetDirectoryName(exe), ExePath = exe, IconSource = exe,
            };
            lock (_gate)
            {
                _custom.RemoveAll(c => c.Id == item.Id);
                _custom.Add(item);
                Json.Write(_customPath, _custom);
                _items.RemoveAll(i => i.Id == item.Id);
                if (!_meta.TryGetValue(item.Id, out var meta)) _meta[item.Id] = meta = new ItemMeta();
                meta.Hidden = false;
                item.Meta = meta;
                _items.Add(item);
                Index();
            }
            Changed?.Invoke();
            return item;
        }

        public bool IsCustom(LibraryItem item) => item.Id.StartsWith("mine:", StringComparison.Ordinal);

        public void RemoveCustom(LibraryItem item)
        {
            lock (_gate)
            {
                _custom.RemoveAll(c => c.Id == item.Id);
                Json.Write(_customPath, _custom);
                _items.RemoveAll(i => i.Id == item.Id);
                Index();
            }
            Changed?.Invoke();
        }

        // ---- Launching and running -------------------------------------------------------------------------------

        public bool Launch(LibraryItem item)
        {
            if (TestGuard.Active && !item.Target.EndsWith("\\PadLounge.Tests.exe", StringComparison.OrdinalIgnoreCase)) { Log.Info("Dry run: launch " + item.Id); return true; }
            try
            {
                var info = new ProcessStartInfo(item.Target, item.Arguments ?? "") { UseShellExecute = true };
                if (!string.IsNullOrEmpty(item.WorkingDir)) info.WorkingDirectory = item.WorkingDir;
                using var p = Process.Start(info);
                Update(item, m => m.LastPlayed = Clock.UnixNow);
                Log.Info("Launched " + item.Id);
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception || ex is FileNotFoundException || ex is InvalidOperationException)
            {
                Log.Error("Launch " + item.Id, ex);
                return false;
            }
        }

        /// <summary>The library item a program belongs to, or null.</summary>
        public LibraryItem Find(string processPath, string aumid = null)
        {
            lock (_gate)
            {
                if (!string.IsNullOrEmpty(processPath))
                {
                    if (_byExe.TryGetValue(processPath, out var exact)) return exact;
                    foreach (var item in _byFolder) if (IsInside(processPath, item.InstallDir)) return item;
                }
                return string.IsNullOrEmpty(aumid) ? null : _items.FirstOrDefault(i => string.Equals(i.Aumid, aumid, StringComparison.OrdinalIgnoreCase));
            }
        }

        internal static bool IsInside(string path, string folder) =>
            path.Length > folder.Length && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
            (folder.EndsWith("\\", StringComparison.Ordinal) || path[folder.Length] == '\\');

        /// <summary>Which mode the controller should use for a program, or null to detect it.</summary>
        public static PadMode? RuleFor(LibraryItem item)
        {
            if (item == null) return null;
            if (item.Meta.Mode == "Game") return PadMode.Game;
            if (item.Meta.Mode == "Desktop") return PadMode.Desktop;
            return item.Kind == ItemKind.Game ? PadMode.Game : null;
        }

        public AppWindow FindWindow(LibraryItem item) => WindowManager.List().FirstOrDefault(w => Find(w.ProcessPath, w.Aumid)?.Id == item.Id);

        void Watch()
        {
            if (_savedOnly || Interlocked.Exchange(ref _watching, 1) == 1) return;
            try
            {
                var now = Clock.Ms;
                var elapsed = Math.Min(10, (now - _lastWatch) / 1000);
                _lastWatch = now;
                var open = new HashSet<string>();
                foreach (var w in WindowManager.List())
                {
                    var item = Find(w.ProcessPath, w.Aumid);
                    if (item != null) open.Add(item.Id);
                }

                List<LibraryItem> all;
                lock (_gate) all = _items.ToList();
                foreach (var item in all)
                {
                    var running = open.Contains(item.Id);
                    if (running && item.Kind == ItemKind.Game) lock (_gate) { item.Meta.PlaySeconds += elapsed; item.Meta.LastPlayed = Clock.UnixNow; }
                    if (running == item.Running) continue;
                    item.Running = running;
                    if (running) _sessions.Add(item.Id);
                    else if (_sessions.Remove(item.Id)) lock (_gate) SaveMeta();
                    RunningChanged?.Invoke(item, running);
                }
                if (now - _lastSave > 60000 && all.Any(i => i.Running && i.Kind == ItemKind.Game)) lock (_gate) SaveMeta();
            }
            catch (Exception ex) { Log.Error("Running apps", ex); }
            finally { Interlocked.Exchange(ref _watching, 0); }
        }

        public void Dispose()
        {
            _watch?.Dispose();
            lock (_gate) SaveMeta();
        }
    }
}
