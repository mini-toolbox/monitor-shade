# 随鼠遮屏 · MonitorShade

MonitorShade 是一个用于 Windows 扩展桌面的托盘工具。默认情况下，鼠标移出哪块屏幕，那块屏幕就立即显示纯黑，移回即恢复。遮罩覆盖任务栏，让闲置 OLED 屏上的游戏界面、血条或任务栏少显示一段时间。

## 运行

在 Windows 10/11 上打开本项目的 `dist` 文件夹，双击 `MonitorShade.exe`。右击任务栏通知区域里的绿色显示器图标即可设置。如果图标被折叠，先点任务栏的向上箭头。

| 操作 | 效果 |
| --- | --- |
| 右击 → 移出多久后变黑 | 可选立即、1 秒、3 秒、5 秒或 10 秒 |
| 右击 → 保持常亮的屏幕 | 勾选要持续查看的屏幕，例如放攻略或视频的副屏 |
| 按 **Ctrl + Alt + F10** 或双击托盘图标 | 暂停并立即恢复全部画面，再次操作继续自动遮黑 |
| 右击 → 退出 | 移除所有遮罩并关闭程序 |

延时和常亮选择会保存到 `%LOCALAPPDATA%\MiniToolbox\MonitorShade\settings.txt`。常亮选择跟随 Windows 分配的显示器编号，更换接口后可在菜单中重新核对。只有一块独立桌面时，程序自动保持亮屏。需要分别控制各屏时，请在 Windows 显示设置中选择“扩展这些显示器”。

游戏建议使用**无边框窗口**模式。独占全屏游戏可能显示在遮罩上方，锁定鼠标的游戏需要先释放鼠标才能跨屏。画面变黑后，游戏仍在运行。显示器的硬件待机由 Windows 电源设置控制。

## 从源码构建

在仓库根目录打开 PowerShell 并运行以下命令。构建脚本使用 Windows 上 .NET Framework 4.8 系列自带的 C# 编译器。

```powershell
.\build.cmd test
.\dist\MonitorShade.exe
```

第一条命令生成 `dist\MonitorShade.exe` 并运行跨屏行为测试，第二条启动托盘工具。只需构建时可运行 `.\build.cmd`。可执行文件可单独复制到另一台装有 .NET Framework 4.8 或更新 4.x 版本的 Windows 电脑。源码在 `src\MonitorShade\`，测试在 `tests\`。
