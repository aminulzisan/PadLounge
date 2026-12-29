using System;
using System.Collections.Generic;
using System.IO;
using PadLounge.Input;

namespace PadLounge.Core
{
    /// <summary>User preferences. Plain public properties so they serialise directly to settings.json.</summary>
    internal sealed class Settings
    {
        // General
        public bool Sounds { get; set; } = true;
        public bool ReduceMotion { get; set; }
        public bool ReturnAfterGame { get; set; } = true;
        public bool OpenOnConnect { get; set; }
        public string Highlight { get; set; } = "Blue";
        public int Display { get; set; }

        // Controller
        public string Glyphs { get; set; } = "Auto";          // Auto, Xbox, PlayStation
        public bool SwapConfirm { get; set; }
        public bool Vibration { get; set; } = true;
        public bool GuideChord { get; set; } = true;          // View + Menu acts as the Guide button
        public bool ReadDirectly { get; set; } = true;        // controllers that Windows does not offer as Xbox controllers
        public int CursorSpeed { get; set; } = 5;             // 1 to 10
        public int ScrollSpeed { get; set; } = 5;             // 1 to 10
        public int DeadZone { get; set; } = 14;               // percent
        public bool TouchpadCursor { get; set; } = true;

        // Typing
        public bool AutoKeyboard { get; set; } = true;
        public string KeyboardLayout { get; set; } = "QWERTY";

        public Dictionary<string, string> Buttons { get; set; } = new();
        /// <summary>What the controller does in programs that are not in the library, by exe path.</summary>
        public Dictionary<string, string> AppModes { get; set; } = new();
        /// <summary>Button maps made in the setup screen, by "vendor:product". The words are explained at <see cref="PadMap"/>.</summary>
        public Dictionary<string, string> PadMaps { get; set; } = new();
        public bool SeenWelcome { get; set; }

        string _path;

        public static Settings Load(string dataDir)
        {
            var path = Path.Combine(dataDir, "settings.json");
            var s = Json.Read<Settings>(path) ?? new Settings();
            s._path = path;
            s.Buttons ??= new Dictionary<string, string>();
            s.AppModes ??= new Dictionary<string, string>();
            s.PadMaps ??= new Dictionary<string, string>();
            s.CursorSpeed = MathX.Clamp(s.CursorSpeed, 1, 10);
            s.ScrollSpeed = MathX.Clamp(s.ScrollSpeed, 1, 10);
            s.DeadZone = MathX.Clamp(s.DeadZone, 4, 40);
            return s;
        }

        public void Save() { if (_path != null) Json.Write(_path, this); }

        public PadAction ActionFor(PadButton button)
        {
            if (Buttons.TryGetValue(button.ToString(), out var name) && Enum.TryParse(name, out PadAction action)) return action;
            return ButtonMap.Default(button);
        }

        public void SetAction(PadButton button, PadAction action)
        {
            // Copy on write: the controller thread reads this map while the UI edits it.
            var next = new Dictionary<string, string>(Buttons);
            if (action == ButtonMap.Default(button)) next.Remove(button.ToString());
            else next[button.ToString()] = action.ToString();
            Buttons = next;
        }

        public string PadMapFor(string model) => PadMaps.TryGetValue(model, out var map) ? map : null;

        /// <summary>Null goes back to the usual map.</summary>
        public void SetPadMap(string model, string map)
        {
            var next = new Dictionary<string, string>(PadMaps);
            if (map == null) next.Remove(model); else next[model] = map;
            PadMaps = next;
        }

        public string ModeFor(string exe) => AppModes.TryGetValue(exe.ToLowerInvariant(), out var mode) ? mode : null;

        public void SetModeFor(string exe, string mode)
        {
            var next = new Dictionary<string, string>(AppModes);
            if (mode == null) next.Remove(exe.ToLowerInvariant()); else next[exe.ToLowerInvariant()] = mode;
            AppModes = next;
        }
    }
}
