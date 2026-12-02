using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorShade
{
    internal sealed class TrayControls : IDisposable
    {
        private readonly NotifyIcon trayIcon;
        private readonly Icon activeIcon;
        private readonly Icon pausedIcon;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem pauseItem;
        private readonly ToolStripMenuItem pinMenu;
        private readonly Dictionary<int, ToolStripMenuItem> delayChoices =
            new Dictionary<int, ToolStripMenuItem>();
        private readonly HotkeyWindow hotkey;
        private readonly Action<string> togglePin;
        private IList<DisplayInfo> displays = new DisplayInfo[0];
        private ISet<string> pins = new HashSet<string>();
        private bool? lastPaused;
        private int lastDelay = -1;
        private bool disposed;

        public TrayControls(Action togglePause, Action<int> changeDelayMs, Action<string> togglePin, Action exit)
        {
            this.togglePin = togglePin;
            hotkey = new HotkeyWindow(togglePause);
            menu = new ContextMenuStrip();
            pauseItem = new ToolStripMenuItem("暂停遮罩，点亮全部屏幕");
            pauseItem.Click += delegate { togglePause(); };
            menu.Items.Add(pauseItem);
            if (hotkey.Registered)
            {
                pauseItem.ShortcutKeyDisplayString = "Ctrl+Alt+F10";
            }
            else
            {
                menu.Items.Add(new ToolStripMenuItem("快捷键不可用，可双击托盘图标切换") { Enabled = false });
            }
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

            pinMenu = new ToolStripMenuItem("保持常亮的屏幕");
            pinMenu.DropDownItems.Add(new ToolStripMenuItem("未检测到屏幕") { Enabled = false });
            pinMenu.DropDownOpening += delegate { PopulatePinMenu(); };
            menu.Items.Add(pinMenu);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { exit(); });

            activeIcon = DrawMonitorIcon(false);
            pausedIcon = DrawMonitorIcon(true);
            trayIcon = new NotifyIcon();
            trayIcon.ContextMenuStrip = menu;
            trayIcon.Icon = activeIcon;
            trayIcon.Text = "MonitorShade · 鼠标移出后变黑";
            trayIcon.MouseDoubleClick += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    togglePause();
            };
            trayIcon.Visible = true;
        }

        public void Update(bool paused, int delayMs, IList<DisplayInfo> displays, ISet<string> pins)
        {
            this.displays = displays;
            this.pins = pins;
            if (lastPaused != paused)
            {
                lastPaused = paused;
                pauseItem.Text = paused ? "恢复鼠标移出后变黑" : "暂停遮罩，点亮全部屏幕";
                trayIcon.Icon = paused ? pausedIcon : activeIcon;
                trayIcon.Text = paused ? "MonitorShade · 已暂停" : "MonitorShade · 鼠标移出后变黑";
            }
            if (lastDelay != delayMs)
            {
                lastDelay = delayMs;
                foreach (KeyValuePair<int, ToolStripMenuItem> choice in delayChoices)
                    choice.Value.Checked = choice.Key == delayMs;
            }
        }

        // Take the current topology when the submenu opens. Polling must not tear down
        // items while the user is clicking them or create new menu handles every tick.
        private void PopulatePinMenu()
        {
            while (pinMenu.DropDownItems.Count != 0)
            {
                ToolStripItem oldItem = pinMenu.DropDownItems[0];
                pinMenu.DropDownItems.RemoveAt(0);
                oldItem.Dispose();
            }
            foreach (DisplayInfo display in displays)
            {
                string id = display.Id;
                string label = id;
                const string prefix = @"\\.\DISPLAY";
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    label = "显示器 " + id.Substring(prefix.Length);
                label += "   " + display.Bounds.Width + " × " + display.Bounds.Height;
                if (display.Primary)
                    label += "（主屏）";
                ToolStripMenuItem item = new ToolStripMenuItem(label);
                item.Checked = pins.Contains(id);
                item.Click += delegate
                {
                    foreach (DisplayInfo connected in displays)
                    {
                        if (string.Equals(connected.Id, id, StringComparison.OrdinalIgnoreCase))
                        {
                            togglePin(id);
                            return;
                        }
                    }
                };
                pinMenu.DropDownItems.Add(item);
            }
            if (displays.Count == 0)
                pinMenu.DropDownItems.Add(new ToolStripMenuItem("未检测到屏幕") { Enabled = false });
        }

        private static Icon DrawMonitorIcon(bool paused)
        {
            using (Bitmap bitmap = new Bitmap(32, 32))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            using (Brush panel = new SolidBrush(paused ? Color.FromArgb(108, 116, 124) : Color.FromArgb(21, 112, 93)))
            {
                graphics.Clear(Color.Transparent);
                graphics.FillRectangle(Brushes.WhiteSmoke, 1, 4, 30, 21);
                graphics.FillRectangle(panel, 3, 6, 26, 17);
                graphics.FillRectangle(Brushes.WhiteSmoke, 14, 25, 4, 3);
                graphics.FillRectangle(Brushes.WhiteSmoke, 8, 28, 16, 2);
                if (paused)
                {
                    graphics.FillRectangle(Brushes.WhiteSmoke, 12, 10, 3, 9);
                    graphics.FillRectangle(Brushes.WhiteSmoke, 17, 10, 3, 9);
                }
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon temporary = Icon.FromHandle(handle))
                        return (Icon)temporary.Clone();
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            hotkey.Dispose();
            trayIcon.Visible = false;
            trayIcon.Dispose();
            menu.Dispose();
            activeIcon.Dispose();
            pausedIcon.Dispose();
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
