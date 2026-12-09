using System;
using System.Drawing;
using System.IO;

namespace MonitorShade
{
    internal sealed class IconAsset : IDisposable
    {
        private readonly Stream stream;
        public Size RequestedSize { get; private set; }
        public Icon Icon { get; private set; }

        public IconAsset(Size size)
        {
            const string name = "MonitorShade.Icons.MonitorShade.ico";
            RequestedSize = size;
            stream = typeof(IconAsset).Assembly.GetManifestResourceStream(name);
            if (stream == null) throw new InvalidOperationException("缺少图标资源 " + name);
            try { Icon = new Icon(stream, size); }
            catch { stream.Dispose(); throw; }
        }

        public void Dispose()
        {
            Icon.Dispose();
            stream.Dispose();
        }
    }
}
