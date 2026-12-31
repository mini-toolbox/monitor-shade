using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace MonitorShade
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public int Left, Top, Right, Bottom;

        public Rectangle ToRectangle()
        {
            return Rectangle.FromLTRB(Left, Top, Right, Bottom);
        }
    }

    internal sealed class DisplayInfo
    {
        public string Id { get; private set; }
        public Rectangle Bounds { get; private set; }
        public bool Primary { get; private set; }
        public uint Dpi { get; private set; }

        public DisplayInfo(string id, Rectangle bounds, bool primary, uint dpi)
        {
            Id = id;
            Bounds = bounds;
            Primary = primary;
            Dpi = dpi;
        }
    }

    internal static class DesktopDisplays
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect WorkArea;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string Device;
        }

        private delegate bool EnumMonitor(IntPtr monitor, IntPtr dc, IntPtr clip, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumMonitor callback, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out Point point);

        [DllImport("user32.dll")]
        internal static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        public static List<DisplayInfo> Read()
        {
            var displays = new List<DisplayInfo>();
            bool complete = true;
            bool enumerated = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr monitor, IntPtr dc, IntPtr clip, IntPtr data)
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                if (!GetMonitorInfo(monitor, ref info))
                {
                    complete = false;
                    return false;
                }
                uint dpiX, dpiY;
                if (GetDpiForMonitor(monitor, 0, out dpiX, out dpiY) != 0) dpiY = 0; // MDT_EFFECTIVE_DPI
                displays.Add(new DisplayInfo(info.Device, info.Monitor.ToRectangle(), (info.Flags & 1) != 0, dpiY));
                return true;
            }, IntPtr.Zero);
            if (!enumerated || !complete)
                displays.Clear();
            return displays;
        }

        public static Point? ReadPointer()
        {
            Point point;
            return GetCursorPos(out point) ? point : (Point?)null;
        }
    }

    // All methods run on the owning UI thread. The native window uses a black
    // background brush and paints its hint directly, without child controls.
    internal sealed class BlackOverlay : IDisposable
    {
        private const int WsPopup = unchecked((int)0x80000000);
        private const int WsExTransparent = 0x20;
        private const int WsExToolWindow = 0x80;
        private const int WsExLayered = 0x80000;
        private const int WsExNoActivate = 0x08000000;
        private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoZOrder = 0x4;
        private const uint SwpNoActivate = 0x10, SwpShowWindow = 0x40, SwpHideWindow = 0x80;
        private const uint CsVRedraw = 0x1, CsHRedraw = 0x2;
        private const uint WmPaint = 0x000f;
        private const uint WmDpiChanged = 0x02e0;
        private const string ClassName = "MonitorShade.BlackOverlay";
        private const string IdleHintProperty = "MonitorShade.IdleHint";
        private const string Title = "随鼠遮屏 · MonitorShade";
        private const string Hint = "已自动遮黑，鼠标移入即可恢复显示。";
        private const string IdleHint = "已闲置遮黑，移动鼠标即可恢复显示。";
        private static readonly Color TitleColor = Color.FromArgb(160, 160, 160);
        private static readonly Color HintColor = Color.FromArgb(128, 128, 128);
        private static readonly IntPtr Topmost = new IntPtr(-1);
        private static readonly IntPtr Instance = GetModuleHandle(null);
        private static readonly WindowProc Procedure = WindowProcedure;
        private static bool registered;
        private IntPtr handle;
        private Rectangle lastBounds;
        private bool visible;
        private bool showingIdleHint;
        private bool disposed;

        private delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint Style;
            public WindowProc Procedure;
            public int ClassExtra, WindowExtra;
            public IntPtr Instance, Icon, Cursor, Background;
            public string MenuName, ClassName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintInfo
        {
            public IntPtr Hdc;
            public int Erase;
            public NativeRect Bounds;
            public int Restore, Update;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] Reserved;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClass(ref WindowClass cls);

        [DllImport("gdi32.dll")]
        private static extern IntPtr GetStockObject(int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string title, int style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr window, out PaintInfo paint);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr window, ref PaintInfo paint);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out NativeRect bounds);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr window, IntPtr bounds, bool erase);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetProp(IntPtr window, string name);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetProp(IntPtr window, string name, IntPtr value);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr RemoveProp(IntPtr window, string name);

        private static IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        {
            if (message == WmPaint)
            {
                PaintHint(window);
                return IntPtr.Zero;
            }
            if (message == WmDpiChanged)
            {
                // The overlay fills the monitor's physical bounds. A scale change only redraws its contents.
                InvalidateRect(window, IntPtr.Zero, true);
                return IntPtr.Zero;
            }
            if (message == 0x0084) // WM_NCHITTEST
                return new IntPtr(-1); // HTTRANSPARENT
            if (message == 0x0021) // WM_MOUSEACTIVATE
                return new IntPtr(3); // MA_NOACTIVATE
            return DefWindowProc(window, message, wParam, lParam);
        }

        private static void PaintHint(IntPtr window)
        {
            PaintInfo paint;
            IntPtr dc = BeginPaint(window, out paint);
            try
            {
                NativeRect bounds;
                if (dc == IntPtr.Zero || !GetClientRect(window, out bounds)) return;

                using (var graphics = Graphics.FromHdc(dc))
                {
                    uint dpi = 0;
                    try { dpi = DesktopDisplays.GetDpiForWindow(window); }
                    catch (EntryPointNotFoundException) { /* Windows versions before 10 1607. */ }
                    string hint = GetProp(window, IdleHintProperty) == IntPtr.Zero ? Hint : IdleHint;
                    DrawHint(graphics, bounds.ToRectangle(), dpi == 0 ? graphics.DpiY : dpi, hint);
                }
            }
            finally { EndPaint(window, ref paint); }
        }

        private static void DrawHint(Graphics graphics, Rectangle bounds, float dpi, string hint)
        {
            float scale = dpi / 96f;
            int iconSize = (int)Math.Round(32 * scale);
            float padding = 12 * scale;
            float lineGap = 12 * scale;
            FontFamily family = SystemFonts.MessageBoxFont.FontFamily;

            using (var icon = new IconAsset(new Size(iconSize, iconSize)))
            using (var titleFont = new Font(family, 18f * dpi / 72f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var hintFont = new Font(family, 14f * dpi / 72f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var titleBrush = new SolidBrush(TitleColor))
            using (var hintBrush = new SolidBrush(HintColor))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
            {
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float maxTitleWidth = Math.Max(1, bounds.Width - iconSize - 3 * padding);
                float titleWidth = Math.Min(graphics.MeasureString(Title, titleFont).Width, maxTitleWidth);
                float rowWidth = iconSize + padding + titleWidth;
                float rowHeight = Math.Max(iconSize, titleFont.GetHeight(graphics));
                float hintHeight = hintFont.GetHeight(graphics);
                float left = bounds.Left + (bounds.Width - rowWidth) / 2;
                float top = bounds.Top + (bounds.Height - rowHeight - lineGap - hintHeight) / 2;

                var iconBounds = new Rectangle((int)Math.Round(left), (int)Math.Round(top + (rowHeight - iconSize) / 2),
                    iconSize, iconSize);
                graphics.DrawIcon(icon.Icon, iconBounds);
                graphics.DrawString(Title, titleFont, titleBrush,
                    new RectangleF(left + iconSize + padding, top, titleWidth, rowHeight), format);
                graphics.DrawString(hint, hintFont, hintBrush,
                    new RectangleF(bounds.Left + padding, top + rowHeight + lineGap,
                        Math.Max(1, bounds.Width - 2 * padding), hintHeight), format);
            }
        }

        private void Create(Rectangle bounds)
        {
            if (!registered)
            {
                var cls = new WindowClass {
                    Style = CsVRedraw | CsHRedraw,
                    Procedure = Procedure,
                    Instance = Instance,
                    Background = GetStockObject(4), // BLACK_BRUSH
                    ClassName = ClassName
                };
                if (RegisterClass(ref cls) == 0)
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                registered = true;
            }

            // WS_EX_TRANSPARENT on a layered window passes mouse input to the windows
            // underneath, including windows owned by other processes.
            int styles = WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow;
            handle = CreateWindowEx(styles, ClassName, null, WsPopup, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                IntPtr.Zero, IntPtr.Zero, Instance, IntPtr.Zero);
            if (handle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            showingIdleHint = false;
            if (!SetLayeredWindowAttributes(handle, 0, 255, 2)) // LWA_ALPHA, fully opaque
            {
                var error = new Win32Exception(Marshal.GetLastWin32Error());
                Destroy();
                throw error;
            }
        }

        public void Show(Rectangle bounds, bool idleShade)
        {
            if (disposed)
                throw new ObjectDisposedException("BlackOverlay");
            if (visible && bounds == lastBounds && showingIdleHint == idleShade)
                return;
            if (handle == IntPtr.Zero)
                Create(bounds);
            if (showingIdleHint != idleShade)
            {
                if (idleShade)
                {
                    if (!SetProp(handle, IdleHintProperty, new IntPtr(1)))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                else RemoveProp(handle, IdleHintProperty);
                InvalidateRect(handle, IntPtr.Zero, true);
                showingIdleHint = idleShade;
            }
            if (!SetWindowPos(handle, Topmost, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                              SwpNoActivate | SwpShowWindow))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            visible = true;
            lastBounds = bounds;
        }

        public void Hide()
        {
            if (!visible)
                return;
            if (!SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                              SwpNoActivate | SwpNoZOrder | SwpNoMove | SwpNoSize | SwpHideWindow))
                Destroy();
            visible = false;
        }

        private void Destroy()
        {
            if (handle == IntPtr.Zero) return;
            if (showingIdleHint) RemoveProp(handle, IdleHintProperty);
            DestroyWindow(handle);
            handle = IntPtr.Zero;
        }

        public void Dispose()
        {
            Destroy();
            visible = false;
            disposed = true;
        }
    }
}
