# ToGIF

Windows 录屏转 GIF 小工具，支持框选区域、全屏录制、暂停续录和循环预览。画面在本机编码，无需联网或安装 FFmpeg。

## 下载和使用

在 [发布页](https://github.com/GaLen-He/ToGIF/releases) 下载 `ToGIF.exe`，或解压带中文说明的 `ToGIF-Windows-x64.zip`。运行环境为 64 位 Windows 10 / 11 和 .NET Framework 4.8。

点击 **开始录制** 后拖动鼠标框选，按 **F7** 暂停或继续，按 **F8** 停止。预览后点击 **保存 GIF**。每次最多录制 3 分钟，文件达到约 150 MB 时会自动停止。详见[使用说明](使用说明.md)。

## 从源码构建

在 Windows 上安装 .NET SDK 8 和 .NET Framework 4.8，使用 PowerShell 在仓库根目录运行以下命令。

```powershell
.\build.ps1
```

脚本使用 SDK 自带的 Roslyn 编译器，生成单文件 `ToGIF.exe`。

## 测试

- ` .\build.ps1 -Test ` 编译并运行编码、暂停续录和界面测试。
- `python tests/check.py` 用 Pillow 校验上述测试生成的 GIF，需要先安装 Pillow。
- ` .\build\Tests.exe screen ` 需要交互式桌面。测试会打开自绘窗口，调用屏幕采集并检查录制、预览和保存流程。请保持测试窗口无遮挡。

测试输出位于 `build/`，不随源码提交。
