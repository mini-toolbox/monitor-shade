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
        private readonly ToolStripMenuItem pauseItem;
        private readonly ToolStripMenuItem emptyItem;
        private readonly Dictionary<string, ToolStripMenuItem> screenItems =
            new Dictionary<string, ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, ToolStripMenuItem> delayChoices =
            new Dictionary<int, ToolStripMenuItem>();
        private readonly HotkeyWindow hotkey;
        private readonly Action<string> toggleScreen;
        private IList<DisplayInfo> displays = new DisplayInfo[0];
        private bool keepOpenForScreenClick;
        private bool disposed;

        public TrayControls(Action togglePause, Action<int> changeDelayMs, Action<string> toggleScreen, Action exit)
        {
            this.toggleScreen = toggleScreen;
            hotkey = new HotkeyWindow(togglePause);
            menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripLabel("鼠标移出后变黑的屏幕") { Enabled = false });
            emptyItem = new ToolStripMenuItem("未检测到屏幕") { Enabled = false };
            menu.Items.Add(emptyItem);
            menu.Items.Add(new ToolStripSeparator());

            pauseItem = new ToolStripMenuItem("暂停遮黑");
            pauseItem.Click += delegate { togglePause(); };
            menu.Items.Add(pauseItem);
            if (hotkey.Registered)
                pauseItem.ShortcutKeyDisplayString = "Ctrl+Alt+F10";
            else
                pauseItem.ToolTipText = "快捷键不可用，可双击托盘图标切换";

            var delayMenu = new ToolStripMenuItem("遮黑延时");
            foreach (int delay in new int[] { 0, 1000, 3000, 5000, 10000 })
            {
                int value = delay;
                var choice = new ToolStripMenuItem(value == 0 ? "立即" : (value / 1000) + " 秒");
                choice.Click += delegate { changeDelayMs(value); };
                delayChoices.Add(value, choice);
                delayMenu.DropDownItems.Add(choice);
            }
            menu.Items.Add(delayMenu);
            menu.Items.Add("退出", null, delegate { exit(); });
            menu.Opening += delegate { ArrangeScreenItems(); };
            menu.ItemClicked += delegate(object sender, ToolStripItemClickedEventArgs args)
            {
                keepOpenForScreenClick = args.ClickedItem.Tag is string;
            };
            menu.Closing += delegate(object sender, ToolStripDropDownClosingEventArgs args)
            {
                if (keepOpenForScreenClick && args.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
                    args.Cancel = true;
                keepOpenForScreenClick = false;
            };

            trayIcon = new NotifyIcon();
            trayIcon.ContextMenuStrip = menu;
            trayIcon.Text = "随鼠遮屏";
            trayIcon.MouseDoubleClick += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    togglePause();
            };
        }

        public void Update(Preferences settings, IList<DisplayInfo> displays)
        {
            this.displays = displays;
            foreach (var pair in screenItems)
            {
                if (IsConnected(pair.Key)) continue;
                pair.Value.Enabled = false;
                pair.Value.Checked = false;
                pair.Value.Text = ScreenName(pair.Key) + "（已断开）";
            }

            var selected = new List<string>();
            foreach (DisplayInfo display in displays)
            {
                string name = ScreenName(display.Id);
                ToolStripMenuItem item;
                if (!screenItems.TryGetValue(display.Id, out item))
                {
                    item = new ToolStripMenuItem { Tag = display.Id };
                    item.Click += OnScreenClick;
                    screenItems.Add(display.Id, item);
                    menu.Items.Insert(menu.Items.IndexOf(emptyItem), item);
                }
                item.Enabled = true;
                item.Text = name + (display.Primary ? "（主屏）" : "");
                item.Checked = settings.IsSelected(display.Id);
                if (item.Checked) selected.Add(name);
            }
            emptyItem.Available = displays.Count == 0;
            pauseItem.Text = settings.Paused ? "恢复遮黑" : "暂停遮黑";
            foreach (var choice in delayChoices)
                choice.Value.Checked = choice.Key == settings.DelayMs;

            string prefix = settings.Paused ? "随鼠遮屏 · 已暂停 · " : "随鼠遮屏 · ";
            string selection = selected.Count == 0 ? "未勾选屏幕" : "已选" + string.Join("、", selected);
            if (displays.Count == 0) selection = "未检测到屏幕";
            // .NET Framework NotifyIcon.Text accepts up to 63 UTF-16 code units.
            if (prefix.Length + selection.Length > 63)
                selection = "已选 " + selected.Count + " 块屏幕";
            UpdateIcon();
            trayIcon.Text = prefix + selection;
            if (!trayIcon.Visible) trayIcon.Visible = true;
        }

        private void OnScreenClick(object sender, EventArgs args)
        {
            string id = (string)((ToolStripMenuItem)sender).Tag;
            if (IsConnected(id)) toggleScreen(id);
        }

        // Disable unplugged rows in place while a click may be in flight. Remove
        // and reorder rows only on the next opening, before the menu is interactive.
        private void ArrangeScreenItems()
        {
            foreach (string id in new List<string>(screenItems.Keys))
            {
                if (IsConnected(id)) continue;
                ToolStripMenuItem old = screenItems[id];
                menu.Items.Remove(old);
                screenItems.Remove(id);
                old.Dispose();
            }
            for (int i = 0; i < displays.Count; i++)
            {
                ToolStripMenuItem item = screenItems[displays[i].Id];
                if (menu.Items[i + 1] == item) continue;
                menu.Items.Remove(item);
                menu.Items.Insert(i + 1, item);
            }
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
