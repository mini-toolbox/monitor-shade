using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("MonitorShade")]
[assembly: AssemblyDescription("跟随鼠标，遮黑闲置显示器")]
[assembly: AssemblyProduct("Mini Toolbox")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace MonitorShade
{
    internal static class Program
    {
        [STAThread]
        private static int Main()
        {
            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\MiniToolbox.MonitorShade", out firstInstance))
            {
                if (!firstInstance)
                {
                    MessageBox.Show("工具已经在运行。右击任务栏通知区域的“随鼠遮屏”图标即可设置。",
                        "随鼠遮屏", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                try
                {
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var context = new ShadeContext())
                        Application.Run(context);
                    return 0;
                }
                catch (Exception error)
                {
                    MessageBox.Show("随鼠遮屏已停止。\n" + error.Message, "随鼠遮屏",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
        }
    }
}
