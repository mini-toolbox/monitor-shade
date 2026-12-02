using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MonitorShade
{
    internal enum ShadeMode { Focus, Single, Reference }
    internal enum IconStyle { MoonPointer, DeskLamp, Shutters, Blink, PrivacyCover, HiddenEye }

    internal sealed class Preferences
    {
        private const IconStyle DefaultIcon = IconStyle.Blink;
        public int DelayMs = 0;
        public ShadeMode Mode = ShadeMode.Focus;
        public IconStyle IconStyle = DefaultIcon;
        public bool AllOn;
        public string SingleId;
        public readonly HashSet<string> Pins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string path;

        public Preferences(string path)
        {
            this.path = path;
        }

        public bool CanShade(string id)
        {
            if (AllOn || string.IsNullOrEmpty(id)) return false;
            switch (Mode)
            {
                case ShadeMode.Focus: return true;
                case ShadeMode.Single: return string.Equals(SingleId, id, StringComparison.OrdinalIgnoreCase);
                case ShadeMode.Reference: return !Pins.Contains(id);
                default: return false;
            }
        }

        public void Load()
        {
            if (!File.Exists(path)) return;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            ShadeMode? savedMode = null;
            AllOn = false;
            SingleId = null;
            DelayMs = 0;
            IconStyle = DefaultIcon;
            Pins.Clear();
            foreach (string line in lines)
            {
                int separator = line.IndexOf('=');
                if (separator < 0) continue;
                string value = line.Substring(separator + 1);
                switch (line.Substring(0, separator))
                {
                    case "delayMs":
                        int ms;
                        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ms)
                            && (ms == 0 || ms == 1000 || ms == 3000 || ms == 5000 || ms == 10000))
                            DelayMs = ms;
                        break;
                    case "pin":
                        if (value.Length > 0) Pins.Add(value);
                        break;
                    case "mode":
                        ShadeMode mode;
                        if (Enum.TryParse(value, true, out mode) && Enum.IsDefined(typeof(ShadeMode), mode))
                            savedMode = mode;
                        break;
                    case "allOn":
                        bool allOn;
                        if (bool.TryParse(value, out allOn)) AllOn = allOn;
                        break;
                    case "iconStyle":
                        IconStyle style;
                        if (Enum.TryParse(value, true, out style) && Enum.IsDefined(typeof(IconStyle), style))
                            IconStyle = style;
                        break;
                    case "singleId":
                        if (value.Length > 0) SingleId = value;
                        break;
                }
            }
            // Older files used pin entries to mark displays as always lit.
            Mode = savedMode ?? (Pins.Count == 0 ? ShadeMode.Focus : ShadeMode.Reference);
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            var lines = new List<string> {
                "delayMs=" + DelayMs.ToString(CultureInfo.InvariantCulture),
                "mode=" + Mode,
                "iconStyle=" + IconStyle,
                "allOn=" + (AllOn ? "true" : "false")
            };
            if (!string.IsNullOrEmpty(SingleId)) lines.Add("singleId=" + SingleId);
            foreach (string id in Pins) lines.Add("pin=" + id);
            File.WriteAllLines(temp, lines, Encoding.UTF8);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}
