# 复制回执 · CopyCue

简体中文 · [English](README.md)

复制回执是一个 Windows 托盘工具。复制完成后，它在当前屏幕短暂显示提示。默认右下角、双语、静音，停留约 1.2 秒。提示期间可以照常打字和点击原窗口。

![复制回执的双语提示卡片](docs/copycue-preview.png)

[下载 Windows 11 x64 版](../../releases/latest)

## 使用

1. 在 Releases 下载文件名以 `win-x64.zip` 结尾的便携包，解压后运行 `CopyCue.exe`。包内已包含 .NET 运行时。启动时会显示提示，再次双击会显示当前运行或暂停状态。
2. 在记事本或浏览器中选中文字并按 `Ctrl+C`。屏幕右下角会显示“复制成功 / Copied to clipboard”。
3. 右键托盘里的绿色对勾，打开新版设置面板。位置有七个选项，包括正中、中上、中下，大小可选紧凑、标准或大号，复制提示可停留 0.4、0.6、0.8、1.2 或 2.0 秒。点击「试播」即可查看当前设置的效果。任务栏折叠图标时，可在任务栏右侧的上箭头里找到它。

![复制回执的托盘设置面板，展示位置、大小和时长](docs/copycue-panel.png)

升级前，先从托盘退出正在运行的旧版，再打开新版 EXE。新版会读取已有设置。

默认模式只匹配 `Ctrl+C` 与紧接着发生的剪贴板写入。个别应用会委托其他进程管理剪贴板，或使用自己的复制方式。遇到这类情况，切换为“所有剪贴板写入”，即可接收右键菜单、应用按钮和截图等操作带来的“剪贴板已更新”提示。截图工具自己的提示也可能同时显示。

程序只在本地处理快捷键状态、写入时间和剪贴板格式的数量。配置保存在 `%LOCALAPPDATA%\CopyCue\settings.json`。选择登录后启动时，程序会在当前用户的注册表启动项中记录可执行文件路径。移除程序前可在菜单里关闭此项并退出，然后删除解压目录。

## 从源码构建

在 Windows 安装 .NET 10 SDK 后运行以下命令。打包结果位于 `dist`。

```powershell
pwsh -File .\build.ps1
```

以下命令分别运行逻辑检查，以及使用测试数据验证 Windows 消息监听和浮层。支持创建独立窗口站的环境也可添加 `--isolated`，用独立的剪贴板运行同一组检查。

```powershell
dotnet run --project .\checks\CopyCue.Checks
dotnet run --project .\checks\CopyCue.Checks -- --clipboard-messages
```

也可以传入 `--shortcut-routing`。在打开的测试窗口按 `Ctrl+C`，验证 Windows 键盘事件能到达程序。这个测试使用模拟的剪贴板写入。

应用源码采用 [MIT 许可证](LICENSE)。便携包随附 .NET 运行时的许可和第三方声明。`SHA256SUMS.txt` 可用于校验发行 ZIP。
