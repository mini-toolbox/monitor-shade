using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MonitorShade
{
    internal sealed class Preferences
    {
        public int DelayMs = 3000;
        public readonly HashSet<string> Pins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string path;

        public Preferences(string path)
        {
            this.path = path;
        }

        public void Load()
        {
            if (!File.Exists(path)) return;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            foreach (string line in lines)
            {
                if (line.StartsWith("delayMs=", StringComparison.Ordinal))
                {
                    int ms;
                    if (int.TryParse(line.Substring(8), NumberStyles.None, CultureInfo.InvariantCulture, out ms)
                        && (ms == 0 || ms == 1000 || ms == 3000 || ms == 5000 || ms == 10000))
                        DelayMs = ms;
                }
                else if (line.StartsWith("pin=", StringComparison.Ordinal) && line.Length > 4)
                    Pins.Add(line.Substring(4));
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            var lines = new List<string> { "delayMs=" + DelayMs.ToString(CultureInfo.InvariantCulture) };
            foreach (string id in Pins) lines.Add("pin=" + id);
            File.WriteAllLines(temp, lines, Encoding.UTF8);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}
