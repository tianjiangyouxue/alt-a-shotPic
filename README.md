# AltAShot — Alt+A 截图工具

Windows 常驻截图小工具:按 **Alt+A** 全屏冻结、拖拽选区截图,自动复制到剪贴板。

零第三方依赖(单个 exe,基于 .NET Framework 4.x 自带组件),支持多显示器与高 DPI(4K 缩放屏下保持物理像素清晰)。

## 使用

| 操作 | 效果 |
| --- | --- |
| `Alt+A` | 开始截图,拖动鼠标选择区域 |
| 松开鼠标 | 完成截图,自动复制到剪贴板 |
| `Esc` / 右键 | 取消截图 |
| 单击(不拖动) | 取消截图 |
| 双击托盘图标 | 同样开始截图 |

## 在 Claude Code 里贴图

截图后剪贴板同时包含**图片**和**图片文件路径**(截图会先自动保存为 PNG):

| 在 Claude Code 输入框按 | 效果 |
| --- | --- |
| `Ctrl+V` | 粘贴出刚截图的 PNG 路径,Claude 会读取路径中的图片 |
| `Alt+V` | 直接粘贴为图片附件(Windows 版 Claude Code 的图片粘贴键) |

> 默认已开启"截图后自动保存 PNG"(保存到 `图片\AltAShot`),这是路径粘贴的前提。

右键托盘图标菜单:

- **截图**
- **截图后自动保存 PNG** — 保存到 `图片\AltAShot`(如 `D:\Pictures\AltAShot`)
- **打开保存文件夹**
- **开机自动启动** — 安装时已默认开启
- **退出**

## 文件说明

| 文件 | 说明 |
| --- | --- |
| `AltAShot.exe` | 主程序(可直接运行,常驻托盘) |
| `Program.cs` | 源码(C# / WinForms) |
| `build.bat` | 重新编译(调用系统自带 `csc.exe`) |
| `AltAShot.ico` | 程序图标 |
| `test\test_capture.ps1` | 端到端自动测试(会临时移动鼠标并开启自动保存) |

## 注意

- 若 QQ / 微信 等程序也占用了 `Alt+A`,启动时会弹出"热键被占用"提示;
  关闭占用程序后,右键一次托盘菜单即可自动恢复热键。
- 移动 exe 到其他目录后,运行一次程序会自动修正开机自启路径。
- 设置存储:`HKCU\Software\AltAShot`
- 开机自启项:`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AltAShot`
