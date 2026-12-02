using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MonitorShade
{
    internal sealed class Preferences
    {
        private enum LegacyMode { Focus, Single, Reference }

        public int DelayMs;
        public bool Paused;
        private readonly string path;
        // Before the first edit, all screens are selected except old "always on" pins.
        // After editing, the list contains exactly the selected IDs, even when unplugged.
        private bool defaultSelected = true;
        private HashSet<string> screenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public Preferences(string path)
        {
            this.path = path;
        }

        public bool IsSelected(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return defaultSelected ? !screenIds.Contains(id) : screenIds.Contains(id);
        }

        public void ToggleScreen(string id, IEnumerable<string> connectedIds)
        {
            if (string.IsNullOrEmpty(id)) return;
            var connected = new HashSet<string>(connectedIds, StringComparer.OrdinalIgnoreCase);
            if (!connected.Contains(id)) return;
            if (defaultSelected)
            {
                connected.ExceptWith(screenIds);
                screenIds = connected;
                defaultSelected = false;
            }
            if (!screenIds.Remove(id)) screenIds.Add(id);
        }

        public void Load()
        {
            if (!File.Exists(path)) return;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            var values = lines.Select(line => line.Split(new[] { '=' }, 2))
                .Where(parts => parts.Length == 2 && parts[1].Length > 0)
                .ToLookup(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);

            int ms;
            DelayMs = 0;
            if (int.TryParse(values["delayMs"].LastOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out ms)
                && (ms == 1000 || ms == 3000 || ms == 5000 || ms == 10000))
                DelayMs = ms;
            bool.TryParse(values["paused"].LastOrDefault() ?? values["allOn"].LastOrDefault(), out Paused);

            screenIds.Clear();
            if (bool.TryParse(values["defaultSelected"].LastOrDefault(), out defaultSelected))
            {
                screenIds.UnionWith(values[defaultSelected ? "excluded" : "selected"]);
                return;
            }

            // Migrate only the active legacy mode. Other saved choices were dormant.
            LegacyMode mode = values["pin"].Any() ? LegacyMode.Reference : LegacyMode.Focus;
            foreach (string value in values["mode"])
            {
                LegacyMode parsed;
                if (Enum.TryParse(value, true, out parsed) && Enum.IsDefined(typeof(LegacyMode), parsed))
                    mode = parsed;
            }
            defaultSelected = mode != LegacyMode.Single;
            if (mode == LegacyMode.Single)
            {
                string single = values["singleId"].LastOrDefault();
                if (single != null) screenIds.Add(single);
            }
            else if (mode == LegacyMode.Reference)
                screenIds.UnionWith(values["pin"]);
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            var lines = new List<string> {
                "delayMs=" + DelayMs.ToString(CultureInfo.InvariantCulture),
                "paused=" + (Paused ? "true" : "false"),
                "defaultSelected=" + (defaultSelected ? "true" : "false")
            };
            string key = defaultSelected ? "excluded=" : "selected=";
            foreach (string id in screenIds.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
                lines.Add(key + id);
            File.WriteAllLines(temp, lines, Encoding.UTF8);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}
