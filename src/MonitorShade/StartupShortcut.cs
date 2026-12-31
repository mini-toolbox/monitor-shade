using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MonitorShade
{
    internal sealed class StartupShortcut
    {
        private readonly string shortcutPath;
        private readonly string executablePath;

        public StartupShortcut(string startupFolder, string executablePath)
        {
            if (!string.IsNullOrEmpty(startupFolder))
                shortcutPath = Path.Combine(startupFolder, "MiniToolbox.MonitorShade.lnk");
            this.executablePath = executablePath;
        }

        public bool Enabled { get { return File.Exists(shortcutPath); } }

        public void SetEnabled(bool enabled)
        {
            if (shortcutPath == null) throw new IOException("找不到当前用户的启动文件夹。");
            if (!enabled)
            {
                if (Directory.Exists(Path.GetDirectoryName(shortcutPath))) File.Delete(shortcutPath);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath));
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            try
            {
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                try
                {
                    shortcut.TargetPath = executablePath;
                    shortcut.Arguments = "";
                    shortcut.WorkingDirectory = Path.GetDirectoryName(executablePath);
                    shortcut.Description = "随鼠遮屏 · MonitorShade";
                    shortcut.Save();
                }
                finally { Marshal.ReleaseComObject((object)shortcut); }
            }
            finally { Marshal.ReleaseComObject((object)shell); }
        }
    }
}
