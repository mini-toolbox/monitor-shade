using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MonitorShade
{
    internal enum ShadeScope { Single, All, AlwaysOn }

    internal sealed class Preferences
    {
        private enum LegacyMode { Focus, Single, Reference }

        public ShadeScope Scope = ShadeScope.All;
        public string ScreenId;
        public int DelayMs;
        private readonly string path;

        public Preferences(string path)
        {
            this.path = path;
        }

        public bool IsSelected(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return Scope == ShadeScope.All || (Scope == ShadeScope.Single
                && string.Equals(id, ScreenId, StringComparison.OrdinalIgnoreCase));
        }

        public void Load(IEnumerable<string> connectedIds)
        {
            if (!File.Exists(path)) return;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            var values = lines.Select(line => line.Split(new[] { '=' }, 2))
                .Where(parts => parts.Length == 2)
                .ToLookup(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);

            int ms;
            DelayMs = 0;
            if (int.TryParse(values["delayMs"].LastOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out ms)
                && (ms == 1000 || ms == 3000 || ms == 5000 || ms == 10000))
                DelayMs = ms;

            ScreenId = null;
            Scope = ShadeScope.AlwaysOn;
            if (values.Contains("scope"))
            {
                ShadeScope saved;
                if (Enum.TryParse(values["scope"].Last(), true, out saved) && Enum.IsDefined(typeof(ShadeScope), saved))
                {
                    if (saved == ShadeScope.Single) SetSingle(values["screenId"].LastOrDefault());
                    else Scope = saved;
                }
                return;
            }

            bool paused;
            if (bool.TryParse(values["paused"].LastOrDefault() ?? values["allOn"].LastOrDefault(), out paused) && paused)
                return;

            bool defaultSelected;
            if (bool.TryParse(values["defaultSelected"].LastOrDefault(), out defaultSelected))
            {
                MigrateChecklist(defaultSelected, values[defaultSelected ? "excluded" : "selected"], connectedIds);
                return;
            }

            // Older versions kept settings for inactive modes. Use only the active one's IDs.
            LegacyMode mode = values["pin"].Any(id => !string.IsNullOrEmpty(id)) ? LegacyMode.Reference : LegacyMode.Focus;
            foreach (string value in values["mode"])
            {
                LegacyMode parsed;
                if (Enum.TryParse(value, true, out parsed) && Enum.IsDefined(typeof(LegacyMode), parsed))
                    mode = parsed;
            }
            switch (mode)
            {
                case LegacyMode.Focus: Scope = ShadeScope.All; break;
                case LegacyMode.Single: SetSingle(values["singleId"].LastOrDefault(id => !string.IsNullOrEmpty(id))); break;
                case LegacyMode.Reference: MigrateChecklist(true, values["pin"], connectedIds); break;
            }
        }

        private void SetSingle(string id)
        {
            ScreenId = string.IsNullOrWhiteSpace(id) ? null : id;
            Scope = ScreenId == null ? ShadeScope.AlwaysOn : ShadeScope.Single;
        }

        private void MigrateChecklist(bool defaultSelected, IEnumerable<string> storedIds, IEnumerable<string> connectedIds)
        {
            var ids = new HashSet<string>(storedIds.Where(id => !string.IsNullOrEmpty(id)), StringComparer.OrdinalIgnoreCase);
            if (defaultSelected && ids.Count == 0)
            {
                Scope = ShadeScope.All;
                return;
            }
            if (!defaultSelected && ids.Count <= 1)
            {
                SetSingle(ids.FirstOrDefault()); // Keep an explicitly selected screen even while it is disconnected.
                return;
            }

            var connected = new HashSet<string>(connectedIds, StringComparer.OrdinalIgnoreCase);
            if (defaultSelected)
            {
                connected.ExceptWith(ids);
                // With real exclusions, All would also shade those screens if they were reconnected.
                SetSingle(connected.Count == 1 ? connected.First() : null);
            }
            else
            {
                // A partial multi-selection cannot be expressed by the new menu.
                Scope = ids.SetEquals(connected) ? ShadeScope.All : ShadeScope.AlwaysOn;
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            var lines = new List<string> {
                "scope=" + Scope,
                "delayMs=" + DelayMs.ToString(CultureInfo.InvariantCulture)
            };
            if (Scope == ShadeScope.Single && !string.IsNullOrEmpty(ScreenId)) lines.Add("screenId=" + ScreenId);
            File.WriteAllLines(temp, lines, Encoding.UTF8);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}
