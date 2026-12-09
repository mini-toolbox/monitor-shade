using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MonitorShade
{
    internal sealed class ShadeContext : ApplicationContext
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Preferences settings = new Preferences();
        private readonly TrayControls tray;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Dictionary<string, BlackOverlay> overlays =
            new Dictionary<string, BlackOverlay>(StringComparer.OrdinalIgnoreCase);
        private List<DisplayInfo> displays = new List<DisplayInfo>();
        private readonly HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private ShadePolicy policy = new ShadePolicy();
        private string lastActive;
        private long nextDisplayCheck;
        private long overlayRetryAt;
        private int displayChangePending;

        public ShadeContext()
        {
            ReadDisplays();
            nextDisplayCheck = clock.ElapsedMilliseconds + 1000;
            tray = new TrayControls(SelectScope, SetDelay, ExitThread);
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
                (a, b) => a.Id == b.Id && a.Bounds == b.Bounds && a.Primary == b.Primary && a.Dpi == b.Dpi).All(equal => equal))
                return false;

            ClearOverlays();
            displays = current;
            policy = new ShadePolicy();
            return true;
        }

        private void Refresh(bool force)
        {
            long now = clock.ElapsedMilliseconds;
            bool displayChanged = Interlocked.Exchange(ref displayChangePending, 0) != 0;
            if (displayChanged || now >= nextDisplayCheck)
            {
                nextDisplayCheck = now + 1000;
                if (ReadDisplays() || displayChanged) force = true;
            }

            if (overlayRetryAt != 0 && (force || now >= overlayRetryAt))
            {
                overlayRetryAt = 0;
                force = true;
            }

            if (force)
            {
                selected.Clear();
                foreach (DisplayInfo display in displays)
                    if (settings.IsSelected(display.Id)) selected.Add(display.Id);
                tray.Update(settings, displays);
            }

            bool alwaysOn = settings.Scope == ShadeScope.AlwaysOn;
            bool watchPointer = !alwaysOn && selected.Count > 0 && displays.Count > 1;
            if (force) timer.Interval = watchPointer ? 32 : 250;
            string active = null;
            Point pointer;
            if (watchPointer && DesktopDisplays.TryGetPointer(out pointer))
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
            var cover = policy.Update(displays.Select(display => display.Id), active, selected,
                alwaysOn, now, settings.DelayMs);
            if (overlayRetryAt == 0) ApplyOverlays(cover, now);
        }

        private void ApplyOverlays(HashSet<string> cover, long now)
        {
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
                try { overlay.Show(display.Bounds); }
                catch (Win32Exception)
                {
                    // The desktop can change between enumeration and native window placement.
                    ClearOverlays();
                    overlayRetryAt = now + 1000;
                    return;
                }
            }
        }

        private void SelectScope(ShadeScope scope, string id)
        {
            if (scope == ShadeScope.Single &&
                !displays.Any(display => string.Equals(display.Id, id, StringComparison.OrdinalIgnoreCase))) return;
            settings.Scope = scope;
            settings.ScreenId = scope == ShadeScope.Single ? id : null;
            Refresh(true);
        }

        private void SetDelay(int delayMs)
        {
            settings.DelayMs = delayMs;
            Refresh(true);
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
