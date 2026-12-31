using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MonitorShade
{
    internal enum ShadeScope { Single, All, AlwaysOn }

    internal sealed class Preferences
    {
        public const string FileName = "MonitorShade.ini";
        public const int MinuteMs = 60 * 1000;
        public static readonly int[] DelaysMs = { 0, 1000, 3000, 5000, 10000 };
        public static readonly int[] IdleDelaysMs = { 0, MinuteMs, 3 * MinuteMs, 5 * MinuteMs,
            10 * MinuteMs, 15 * MinuteMs, 30 * MinuteMs };

        public ShadeScope Scope = ShadeScope.All;
        public string ScreenId;
        public int DelayMs;
        public int IdleShadeDelayMs;

        public bool IsSelected(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return Scope == ShadeScope.All || (Scope == ShadeScope.Single
                && string.Equals(id, ScreenId, StringComparison.OrdinalIgnoreCase));
        }

        public static Preferences Load(string path, IEnumerable<string> connectedIds)
        {
            var settings = new Preferences();
            if (!File.Exists(path)) return settings;

            string[] lines;
            try { lines = File.ReadAllLines(path); }
            catch (IOException) { return settings; }
            catch (UnauthorizedAccessException) { return settings; }

            var values = lines.Select(line => line.Split(new[] { '=' }, 2))
                .Where(parts => parts.Length == 2)
                .ToLookup(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.OrdinalIgnoreCase);

            ShadeScope scope;
            if (Enum.TryParse(values["scope"].LastOrDefault(), true, out scope) && Enum.IsDefined(typeof(ShadeScope), scope))
            {
                settings.Scope = scope;
                if (scope == ShadeScope.Single)
                {
                    string screenId = values["screenId"].LastOrDefault();
                    settings.ScreenId = connectedIds.FirstOrDefault(id => string.Equals(id, screenId, StringComparison.OrdinalIgnoreCase));
                    if (settings.ScreenId == null) settings.Scope = ShadeScope.AlwaysOn;
                }
            }

            settings.DelayMs = ReadDelay(values["delayMs"].LastOrDefault(), DelaysMs);
            settings.IdleShadeDelayMs = ReadDelay(values["idleShadeDelayMs"].LastOrDefault(), IdleDelaysMs);
            return settings;
        }

        private static int ReadDelay(string value, int[] choices)
        {
            int delayMs;
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out delayMs)
                && Array.IndexOf(choices, delayMs) >= 0 ? delayMs : 0;
        }

        public void Save(string path)
        {
            var lines = new List<string> {
                "[MonitorShade]",
                "scope=" + Scope,
                "delayMs=" + DelayMs.ToString(CultureInfo.InvariantCulture),
                "idleShadeDelayMs=" + IdleShadeDelayMs.ToString(CultureInfo.InvariantCulture)
            };
            if (Scope == ShadeScope.Single) lines.Add("screenId=" + ScreenId);

            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temporaryPath, lines);
                if (File.Exists(path)) File.Replace(temporaryPath, path, null);
                else File.Move(temporaryPath, path);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }
    }
}
