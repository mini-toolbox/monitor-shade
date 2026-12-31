using System;
using System.Collections.Generic;
using System.ComponentModel;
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
        private readonly Preferences settings;
        private readonly string settingsPath;
        private readonly Func<Point?> readPointer;
        private readonly TrayControls tray;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Dictionary<string, BlackOverlay> overlays =
            new Dictionary<string, BlackOverlay>(StringComparer.OrdinalIgnoreCase);
        private List<DisplayInfo> displays = new List<DisplayInfo>();
        private readonly HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private ShadePolicy policy = new ShadePolicy();
        private string lastActive;
        private Point? lastIdlePointer;
        private long lastPointerMoveAt;
        private bool idleShaded;
        private long nextDisplayCheck;
        private long overlayRetryAt;
        private int displayChangePending;
        private bool saveWarningShown;

        public ShadeContext() : this(DesktopDisplays.ReadPointer,
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Preferences.FileName))
        {
        }

        internal ShadeContext(Func<Point?> readPointer, string settingsPath)
        {
            this.readPointer = readPointer;
            this.settingsPath = settingsPath;
            ReadDisplays();
            settings = Preferences.Load(settingsPath, displays.Select(display => display.Id));
            nextDisplayCheck = clock.ElapsedMilliseconds + 1000;
            tray = new TrayControls(SelectScope, SetDelay, SetIdleShadeDelay, ExitThread);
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
            bool watchCrossScreen = !alwaysOn && selected.Count > 0 && displays.Count > 1;
            bool idleShadeEnabled = settings.IdleShadeDelayMs > 0;
            bool watchPointer = watchCrossScreen || idleShadeEnabled;
            Point? pointer = watchPointer ? readPointer() : null;
            bool idleShade = idleShadeEnabled && IsPointerIdle(pointer, now);
            bool idleChanged = idleShade != idleShaded;
            idleShaded = idleShade;
            if (force) timer.Interval = watchPointer ? 32 : 250;
            string active = null;
            if (!idleShade && watchCrossScreen && pointer.HasValue)
            {
                foreach (DisplayInfo display in displays)
                {
                    if (!display.Bounds.Contains(pointer.Value)) continue;
                    active = display.Id;
                    break;
                }
            }
            if (!force && !idleChanged && active == lastActive && now < policy.NextChangeMs) return;
            lastActive = active;
            var cover = policy.Update(displays.Select(display => display.Id), active, selected,
                alwaysOn, now, settings.DelayMs, idleShade);
            if (overlayRetryAt == 0) ApplyOverlays(cover, now);
        }

        private bool IsPointerIdle(Point? pointer, long now)
        {
            if (pointer != lastIdlePointer)
            {
                lastIdlePointer = pointer;
                lastPointerMoveAt = now;
            }
            return pointer.HasValue && now - lastPointerMoveAt >= settings.IdleShadeDelayMs;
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
                try { overlay.Show(display.Bounds, idleShaded); }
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
            ApplyAndSave();
        }

        private void SetDelay(int delayMs)
        {
            settings.DelayMs = delayMs;
            ApplyAndSave();
        }

        private void SetIdleShadeDelay(int delayMs)
        {
            if (settings.IdleShadeDelayMs == delayMs) return;
            settings.IdleShadeDelayMs = delayMs;
            lastIdlePointer = null;
            ApplyAndSave();
        }

        private void ApplyAndSave()
        {
            Refresh(true);
            try { settings.Save(settingsPath); }
            catch (IOException error) { ShowSaveWarning(error); }
            catch (UnauthorizedAccessException error) { ShowSaveWarning(error); }
        }

        private void ShowSaveWarning(Exception error)
        {
            if (saveWarningShown) return;
            saveWarningShown = true;
            MessageBox.Show("设置已在本次运行生效。保存 " + Preferences.FileName + " 失败。\n" + error.Message,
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
