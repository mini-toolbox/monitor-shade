using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorShade
{
    internal sealed class TrayControls : IDisposable
    {
        private readonly NotifyIcon trayIcon;
        private IconAsset currentIcon;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem autoMenu;
        private readonly ToolStripMenuItem allScreensItem;
        private readonly ToolStripMenuItem alwaysOnItem;
        private readonly Dictionary<string, ToolStripMenuItem> screenItems =
            new Dictionary<string, ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> connected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, ToolStripMenuItem> delayChoices =
            new Dictionary<int, ToolStripMenuItem>();
        private readonly Action<ShadeScope, string> selectScope;
        private const string ProjectUrl = "https://github.com/mini-toolbox/monitor-shade";
        private const string AutoShadeHint = "鼠标移出后变黑，移回即亮。";
        private const string DisplayPrefix = @"\\.\DISPLAY";
        private bool disposed;

        public TrayControls(Action<ShadeScope, string> selectScope, Action<int> changeDelayMs, Action exit)
        {
            this.selectScope = selectScope;
            menu = new ContextMenuStrip();

            autoMenu = new ToolStripMenuItem("自动遮黑") { ToolTipText = AutoShadeHint };
            allScreensItem = new ToolStripMenuItem("所有屏幕");
            allScreensItem.Click += delegate { selectScope(ShadeScope.All, null); };
            autoMenu.DropDownItems.Add(allScreensItem);
            autoMenu.DropDownOpening += delegate { ArrangeScreenItems(); };
            menu.Items.Add(autoMenu);

            alwaysOnItem = new ToolStripMenuItem("全部常亮");
            alwaysOnItem.Click += delegate { selectScope(ShadeScope.AlwaysOn, null); };
            menu.Items.Add(alwaysOnItem);
            menu.Items.Add(new ToolStripSeparator());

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
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(CreateAboutMenu());
            menu.Items.Add("退出", null, delegate { exit(); });
            trayIcon = new NotifyIcon { ContextMenuStrip = menu, Text = "随鼠遮屏" };
        }

        private static ToolStripMenuItem CreateAboutMenu()
        {
            var about = new ToolStripMenuItem("关于");
            about.DropDownItems.Add(new ToolStripLabel("随鼠遮屏 · MonitorShade"));
            about.DropDownItems.Add(new ToolStripLabel("鼠标离开所选屏幕时自动遮黑，移回即亮。"));
            about.DropDownItems.Add(new ToolStripSeparator());
            var version = typeof(TrayControls).Assembly.GetName().Version;
            about.DropDownItems.Add(new ToolStripLabel("版本 " + version.ToString(3)));
            about.DropDownItems.Add(ProjectUrl, null, delegate
            {
                try { Process.Start(new ProcessStartInfo(ProjectUrl) { UseShellExecute = true }); }
                catch (Win32Exception)
                {
                    MessageBox.Show("请在浏览器中打开：\n" + ProjectUrl, "随鼠遮屏",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            });
            return about;
        }

        public void Update(Preferences settings, IList<DisplayInfo> displays)
        {
            connected.Clear();
            foreach (DisplayInfo display in displays)
            {
                connected.Add(display.Id);
                ToolStripMenuItem item = ScreenItem(display.Id);
                item.Text = ScreenName(display.Id) + (display.Primary ? "（主屏）" : "");
            }

            string selected = settings.Scope == ShadeScope.Single ? settings.ScreenId : null;
            bool offline = selected != null && !connected.Contains(selected);
            if (offline) ScreenItem(selected);
            foreach (var pair in screenItems)
            {
                bool present = connected.Contains(pair.Key);
                bool isSelected = string.Equals(pair.Key, selected, StringComparison.OrdinalIgnoreCase);
                if (!present) pair.Value.Text = ScreenName(pair.Key) + "（已断开）";
                pair.Value.Enabled = present;
                pair.Value.Checked = isSelected;
                pair.Value.Available = present || isSelected;
            }

            allScreensItem.Checked = settings.Scope == ShadeScope.All;
            alwaysOnItem.Checked = settings.Scope == ShadeScope.AlwaysOn;
            foreach (var choice in delayChoices)
                choice.Value.Checked = choice.Key == settings.DelayMs;

            string status = alwaysOnItem.Checked ? "全部常亮" : "自动遮黑 · 所有屏幕";
            if (selected != null)
                status = "自动遮黑 · " + ScreenName(selected) + (offline ? "（已断开）" : "");
            string hint = alwaysOnItem.Checked || offline ? "" : "\n" + AutoShadeHint;
            string tip = "随鼠遮屏 · " + status + hint;
            // NotifyIcon.Text accepts up to 63 UTF-16 code units on .NET Framework.
            if (tip.Length > 63) tip = "随鼠遮屏 · 自动遮黑 · 指定屏幕" + (offline ? "（已断开）" : "") + hint;
            UpdateIcon();
            trayIcon.Text = tip;
            if (!trayIcon.Visible) trayIcon.Visible = true;
        }

        private ToolStripMenuItem ScreenItem(string id)
        {
            ToolStripMenuItem item;
            if (screenItems.TryGetValue(id, out item)) return item;
            item = new ToolStripMenuItem { Tag = id };
            item.Click += delegate { if (connected.Contains(id)) selectScope(ShadeScope.Single, id); };
            screenItems.Add(id, item);
            autoMenu.DropDownItems.Insert(autoMenu.DropDownItems.IndexOf(allScreensItem), item);
            return item;
        }

        // Keep a menu item alive during its own click. Prune stale rows only when
        // the submenu opens again, then place each screen in Windows display order.
        private void ArrangeScreenItems()
        {
            ToolStripItemCollection items = autoMenu.DropDownItems;
            foreach (var pair in screenItems.Where(pair => !pair.Value.Available).ToArray())
            {
                items.Remove(pair.Value);
                screenItems.Remove(pair.Key);
                pair.Value.Dispose();
            }
            int index = 0;
            foreach (var pair in screenItems.OrderBy(pair => ScreenNumber(pair.Key))
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (items[index] != pair.Value)
                {
                    items.Remove(pair.Value);
                    items.Insert(index, pair.Value);
                }
                index++;
            }
        }

        private static int ScreenNumber(string id)
        {
            int number;
            return id.StartsWith(DisplayPrefix, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id.Substring(DisplayPrefix.Length), out number) ? number : int.MaxValue;
        }

        private static string ScreenName(string id)
        {
            return id.StartsWith(DisplayPrefix, StringComparison.OrdinalIgnoreCase)
                ? "屏幕 " + id.Substring(DisplayPrefix.Length) : id;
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

            trayIcon.Visible = false;
            trayIcon.Dispose();
            menu.Dispose();
            if (currentIcon != null) currentIcon.Dispose();
        }
    }
}
