using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorShade
{
    internal sealed class TrayControls : IDisposable
    {
        private readonly NotifyIcon trayIcon;
        private IconAsset currentIcon;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem focusItem;
        private readonly ToolStripMenuItem singleMenu;
        private readonly ToolStripMenuItem referenceMenu;
        private readonly ToolStripMenuItem allOnItem;
        private readonly Dictionary<int, ToolStripMenuItem> delayChoices =
            new Dictionary<int, ToolStripMenuItem>();
        private readonly HotkeyWindow hotkey;
        private readonly Action<ShadeMode, string> selectMode;
        private readonly Action<string> togglePin;
        private IList<DisplayInfo> displays = new DisplayInfo[0];
        private Preferences settings;
        private bool disposed;

        public TrayControls(Action toggleAllOn, Action<int> changeDelayMs, Action<ShadeMode, string> selectMode,
            Action<string> togglePin, Action exit)
        {
            this.selectMode = selectMode;
            this.togglePin = togglePin;
            hotkey = new HotkeyWindow(toggleAllOn);
            menu = new ContextMenuStrip();

            focusItem = new ToolStripMenuItem("专注 · 只亮鼠标所在屏幕");
            focusItem.Click += delegate { selectMode(ShadeMode.Focus, null); };
            menu.Items.Add(focusItem);
            singleMenu = CreateDisplayMenu("单屏防护", PopulateSingleMenu);
            referenceMenu = CreateDisplayMenu("对照办公 · 指定屏幕常亮", PopulateReferenceMenu);
            allOnItem = new ToolStripMenuItem("全部常亮");
            allOnItem.Click += delegate { if (settings != null && !settings.AllOn) toggleAllOn(); };
            menu.Items.Add(allOnItem);
            if (hotkey.Registered)
                allOnItem.ShortcutKeyDisplayString = "Ctrl+Alt+F10";
            else
                menu.Items.Add(new ToolStripMenuItem("快捷键不可用，可双击托盘图标切换") { Enabled = false });

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem delayMenu = new ToolStripMenuItem("移出多久后变黑");
            foreach (int delay in new int[] { 0, 1000, 3000, 5000, 10000 })
            {
                int value = delay;
                ToolStripMenuItem choice = new ToolStripMenuItem(value == 0 ? "立即" : (value / 1000) + " 秒");
                choice.Click += delegate { changeDelayMs(value); };
                delayChoices.Add(value, choice);
                delayMenu.DropDownItems.Add(choice);
            }
            menu.Items.Add(delayMenu);
            menu.Items.Add("退出", null, delegate { exit(); });

            trayIcon = new NotifyIcon();
            trayIcon.ContextMenuStrip = menu;
            trayIcon.Text = "随鼠遮屏";
            trayIcon.MouseDoubleClick += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    toggleAllOn();
            };
        }

        private ToolStripMenuItem CreateDisplayMenu(string text, Action<ToolStripItemCollection> populate)
        {
            var item = new ToolStripMenuItem(text);
            // A submenu needs an initial entry for WinForms to show its arrow.
            item.DropDownItems.Add("未检测到屏幕");
            item.DropDownOpening += delegate
            {
                while (item.DropDownItems.Count > 0)
                {
                    ToolStripItem old = item.DropDownItems[0];
                    item.DropDownItems.RemoveAt(0);
                    old.Dispose();
                }
                if (settings != null)
                    populate(item.DropDownItems);
                if (item.DropDownItems.Count == 0)
                    item.DropDownItems.Add(new ToolStripMenuItem("未检测到屏幕") { Enabled = false });
            };
            menu.Items.Add(item);
            return item;
        }

        public void Update(Preferences settings, IList<DisplayInfo> displays)
        {
            this.settings = settings;
            this.displays = displays;
            focusItem.Checked = !settings.AllOn && settings.Mode == ShadeMode.Focus;
            singleMenu.Checked = !settings.AllOn && settings.Mode == ShadeMode.Single;
            referenceMenu.Checked = !settings.AllOn && settings.Mode == ShadeMode.Reference;
            allOnItem.Checked = settings.AllOn;

            bool missingTarget = !string.IsNullOrEmpty(settings.SingleId) && !IsConnected(settings.SingleId);
            singleMenu.Text = missingTarget && singleMenu.Checked ? "单屏防护（目标已断开）" : "单屏防护";
            UpdateIcon();
            string scene = "专注";
            if (settings.AllOn)
                scene = allOnItem.Text;
            else if (singleMenu.Checked)
                scene = singleMenu.Text;
            else if (referenceMenu.Checked)
                scene = "对照办公";
            trayIcon.Text = "随鼠遮屏 · " + scene;
            if (!trayIcon.Visible) trayIcon.Visible = true;

            foreach (KeyValuePair<int, ToolStripMenuItem> choice in delayChoices)
                choice.Value.Checked = choice.Key == settings.DelayMs;
        }

        private bool IsConnected(string id)
        {
            foreach (DisplayInfo display in displays)
                if (string.Equals(display.Id, id, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static string ScreenName(string id)
        {
            const string prefix = @"\\.\DISPLAY";
            return id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? "屏幕 " + id.Substring(prefix.Length) : id;
        }

        private static string ScreenLabel(DisplayInfo display)
        {
            return ScreenName(display.Id) + "   " + display.Bounds.Width + " × " + display.Bounds.Height
                + (display.Primary ? "（主屏）" : "");
        }

        private void PopulateSingleMenu(ToolStripItemCollection items)
        {
            string target = settings.SingleId;
            if (!string.IsNullOrEmpty(target) && !IsConnected(target))
                items.Add(new ToolStripMenuItem("仅" + ScreenName(target) + "（已断开）") { Checked = true, Enabled = false });

            foreach (DisplayInfo display in displays)
            {
                string id = display.Id;
                var item = new ToolStripMenuItem("仅" + ScreenLabel(display));
                item.Checked = string.Equals(id, target, StringComparison.OrdinalIgnoreCase);
                item.Click += delegate { if (IsConnected(id)) selectMode(ShadeMode.Single, id); };
                items.Add(item);
            }
        }

        private void PopulateReferenceMenu(ToolStripItemCollection items)
        {
            var use = new ToolStripMenuItem("启用已选组合");
            use.Enabled = settings.Pins.Count != 0;
            use.Click += delegate { selectMode(ShadeMode.Reference, null); };
            items.Add(use);
            items.Add(new ToolStripSeparator());
            foreach (DisplayInfo display in displays)
            {
                string id = display.Id;
                var item = new ToolStripMenuItem(ScreenLabel(display));
                item.Checked = settings.Pins.Contains(id);
                item.Click += delegate { if (IsConnected(id)) togglePin(id); };
                items.Add(item);
            }
            foreach (string pin in settings.Pins)
            {
                if (IsConnected(pin)) continue;
                string id = pin;
                var item = new ToolStripMenuItem(ScreenName(id) + "（已断开）") { Checked = true };
                item.Click += delegate { if (settings.Pins.Contains(id)) togglePin(id); };
                items.Add(item);
            }
            if (displays.Count == 0 && settings.Pins.Count == 0)
                items.Add(new ToolStripMenuItem("未检测到屏幕") { Enabled = false });
        }

        private void UpdateIcon()
        {
            Size size = TaskbarIconSize();
            if (currentIcon != null && currentIcon.RequestedSize == size) return;
            var next = new IconAsset(size);
            try { trayIcon.Icon = next.Icon; }
            catch { next.Dispose(); throw; }
            if (currentIcon != null) currentIcon.Dispose();
            currentIcon = next;
        }

        private static Size TaskbarIconSize()
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero)
            {
                try
                {
                    uint dpi = GetDpiForWindow(taskbar);
                    if (dpi != 0)
                    {
                        int width = GetSystemMetricsForDpi(49, dpi);  // SM_CXSMICON
                        int height = GetSystemMetricsForDpi(50, dpi); // SM_CYSMICON
                        if (width > 0 && height > 0) return new Size(width, height);
                    }
                }
                catch (EntryPointNotFoundException) { /* Windows versions before 10 1607. */ }
            }
            return SystemInformation.SmallIconSize;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        private sealed class IconAsset : IDisposable
        {
            private readonly Stream stream;
            public Size RequestedSize { get; private set; }
            public Icon Icon { get; private set; }

            public IconAsset(Size size)
            {
                const string name = "MonitorShade.Icons.MonitorShade.ico";
                RequestedSize = size;
                stream = typeof(TrayControls).Assembly.GetManifestResourceStream(name);
                if (stream == null) throw new InvalidOperationException("缺少托盘图标资源 " + name);
                try { Icon = new Icon(stream, size); }
                catch { stream.Dispose(); throw; }
            }

            public void Dispose()
            {
                Icon.Dispose();
                stream.Dispose();
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            hotkey.Dispose();
            trayIcon.Visible = false;
            trayIcon.Dispose();
            menu.Dispose();
            if (currentIcon != null) currentIcon.Dispose();
        }

        private sealed class HotkeyWindow : NativeWindow, IDisposable
        {
            private const int HotkeyId = 1;
            private const int WmHotkey = 0x0312;
            private const uint ModAlt = 0x0001, ModControl = 0x0002, ModNoRepeat = 0x4000;
            private readonly Action togglePause;

            public HotkeyWindow(Action togglePause)
            {
                this.togglePause = togglePause;
                // HWND_MESSAGE receives WM_HOTKEY without a visible or focusable window.
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
                Registered = RegisterHotKey(Handle, HotkeyId, ModControl | ModAlt | ModNoRepeat, (uint)Keys.F10);
            }

            public bool Registered { get; private set; }

            protected override void WndProc(ref Message message)
            {
                if (message.Msg == WmHotkey && message.WParam.ToInt32() == HotkeyId)
                {
                    togglePause();
                    return;
                }
                base.WndProc(ref message);
            }

            public void Dispose()
            {
                if (Registered)
                    UnregisterHotKey(Handle, HotkeyId);
                Registered = false;
                if (Handle != IntPtr.Zero)
                    DestroyHandle();
            }

            [DllImport("user32.dll")]
            private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

            [DllImport("user32.dll")]
            private static extern bool UnregisterHotKey(IntPtr window, int id);
        }
    }
}
