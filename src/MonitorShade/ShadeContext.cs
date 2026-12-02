using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MonitorShade
{
    internal sealed class ShadeContext : ApplicationContext
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Preferences settings = new Preferences(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MiniToolbox", "MonitorShade", "settings.txt"));
        private readonly TrayControls tray;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Dictionary<string, BlackOverlay> overlays =
            new Dictionary<string, BlackOverlay>(StringComparer.OrdinalIgnoreCase);
        private List<DisplayInfo> displays = new List<DisplayInfo>();
        private ShadePolicy policy = new ShadePolicy();
        private string lastActive;
        private long nextDisplayCheck;
        private int displayChangePending;
        private bool paused;
        private bool saveWarningShown;

        public ShadeContext()
        {
            settings.Load();
            tray = new TrayControls(TogglePause, SetDelay, TogglePin, ExitThread);
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            timer.Tick += delegate { Refresh(false); };
            timer.Interval = 32;
            try
            {
                Refresh(true);
                timer.Start();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void DisplayChanged(object sender, EventArgs args)
        {
            // SystemEvents may call from its own thread. Only the UI thread touches windows.
            Interlocked.Exchange(ref displayChangePending, 1);
        }

        private bool ReadDisplays()
        {
            var current = DesktopDisplays.Read();
            current.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
            if (current.Count == displays.Count && current.Zip(displays,
                (a, b) => a.Id == b.Id && a.Bounds == b.Bounds && a.Primary == b.Primary).All(equal => equal))
                return false;

            ClearOverlays();
            displays = current;
            policy = new ShadePolicy();
            return true;
        }

        private void Refresh(bool force)
        {
            long now = clock.ElapsedMilliseconds;
            if (Interlocked.Exchange(ref displayChangePending, 0) != 0 || now >= nextDisplayCheck)
            {
                nextDisplayCheck = now + 1000;
                if (ReadDisplays()) force = true;
            }

            if (force)
            {
                tray.Update(paused, settings.DelayMs, displays, settings.Pins);
                timer.Interval = paused || displays.Count < 2 ? 250 : 32;
            }

            string active = null;
            Point pointer;
            if (!paused && displays.Count > 1 && DesktopDisplays.TryGetPointer(out pointer))
            {
                foreach (DisplayInfo display in displays)
                {
                    if (!display.Bounds.Contains(pointer)) continue;
                    active = display.Id;
                    break;
                }
            }
            if (!force && active == lastActive && now < policy.NextChangeMs) return;
            lastActive = active;
            var cover = policy.Update(displays.Select(display => display.Id), active, settings.Pins,
                paused, now, settings.DelayMs);

            // Reveal the destination before showing a cover on the screen just left.
            foreach (var pair in overlays)
                if (!cover.Contains(pair.Key)) pair.Value.Hide();
            foreach (DisplayInfo display in displays)
            {
                if (!cover.Contains(display.Id)) continue;
                BlackOverlay overlay;
                if (!overlays.TryGetValue(display.Id, out overlay))
                {
                    overlay = new BlackOverlay();
                    overlays.Add(display.Id, overlay);
                }
                overlay.Show(display.Bounds);
            }
        }

        private void TogglePause()
        {
            paused = !paused;
            Refresh(true);
        }

        private void SetDelay(int delayMs)
        {
            settings.DelayMs = delayMs;
            ApplyAndSave();
        }

        private void TogglePin(string id)
        {
            if (!settings.Pins.Remove(id)) settings.Pins.Add(id);
            ApplyAndSave();
        }

        private void ApplyAndSave()
        {
            Refresh(true);
            try { settings.Save(); }
            catch (IOException) { ShowSaveWarning(); }
            catch (UnauthorizedAccessException) { ShowSaveWarning(); }
        }

        private void ShowSaveWarning()
        {
            if (saveWarningShown) return;
            saveWarningShown = true;
            MessageBox.Show("设置已在本次运行生效。Windows 未能保存设置，下次启动时请重新选择。",
                "随鼠遮屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ClearOverlays()
        {
            foreach (BlackOverlay overlay in overlays.Values) overlay.Dispose();
            overlays.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                SystemEvents.DisplaySettingsChanged -= DisplayChanged;
                ClearOverlays();
                tray.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
