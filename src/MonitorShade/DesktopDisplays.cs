using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace MonitorShade
{
    internal sealed class DisplayInfo
    {
        public string Id { get; private set; }
        public Rectangle Bounds { get; private set; }
        public bool Primary { get; private set; }

        public DisplayInfo(string id, Rectangle bounds, bool primary)
        {
            Id = id;
            Bounds = bounds;
            Primary = primary;
        }
    }

    internal static class DesktopDisplays
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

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
                NativeRect r = info.Monitor;
                displays.Add(new DisplayInfo(info.Device, Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), (info.Flags & 1) != 0));
                return true;
            }, IntPtr.Zero);
            if (!enumerated || !complete)
                displays.Clear();
            return displays;
        }

        public static bool TryGetPointer(out Point point)
        {
            return GetCursorPos(out point);
        }
    }

    // All methods run on the owning UI thread. The native class paints with a solid
    // black brush, including its first frame, and has no frame or child controls.
    internal sealed class BlackOverlay : IDisposable
    {
        private const int WsPopup = unchecked((int)0x80000000);
        private const int WsExTransparent = 0x20;
        private const int WsExToolWindow = 0x80;
        private const int WsExLayered = 0x80000;
        private const int WsExNoActivate = 0x08000000;
        private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoZOrder = 0x4;
        private const uint SwpNoActivate = 0x10, SwpShowWindow = 0x40, SwpHideWindow = 0x80;
        private const string ClassName = "MonitorShade.BlackOverlay";
        private static readonly IntPtr Topmost = new IntPtr(-1);
        private static readonly IntPtr Instance = GetModuleHandle(null);
        private static readonly WindowProc Procedure = WindowProcedure;
        private static bool registered;
        private IntPtr handle;
        private Rectangle lastBounds;
        private bool visible;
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

        private static IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        {
            if (message == 0x0084) // WM_NCHITTEST
                return new IntPtr(-1); // HTTRANSPARENT
            if (message == 0x0021) // WM_MOUSEACTIVATE
                return new IntPtr(3); // MA_NOACTIVATE
            return DefWindowProc(window, message, wParam, lParam);
        }

        private void Create()
        {
            if (!registered)
            {
                var cls = new WindowClass {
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
            handle = CreateWindowEx(styles, ClassName, null, WsPopup, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, Instance, IntPtr.Zero);
            if (handle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!SetLayeredWindowAttributes(handle, 0, 255, 2)) // LWA_ALPHA, fully opaque
            {
                var error = new Win32Exception(Marshal.GetLastWin32Error());
                DestroyWindow(handle);
                handle = IntPtr.Zero;
                throw error;
            }
        }

        public void Show(Rectangle bounds)
        {
            if (disposed)
                throw new ObjectDisposedException("BlackOverlay");
            if (visible && bounds == lastBounds)
                return;
            if (handle == IntPtr.Zero)
                Create();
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
            {
                DestroyWindow(handle);
                handle = IntPtr.Zero;
            }
            visible = false;
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
                DestroyWindow(handle);
            handle = IntPtr.Zero;
            visible = false;
            disposed = true;
        }
    }
}
