# CopyCue · 复制回执

English · [简体中文](README.zh-CN.md)

CopyCue is a Windows tray app that briefly shows a confirmation at the edge of your current display. It defaults to a quiet, bilingual popup in the bottom-right corner that stays for about 1.2 seconds while you keep working in the same window.

![CopyCue popup showing 复制成功 and Copied to clipboard](docs/copycue-preview.png)

[Download for Windows 11 x64](../../releases/latest)

## Use

1. Download the `win-x64.zip` asset from Releases, extract it, and run `CopyCue.exe`. The portable package includes its .NET runtime.
2. Select text in an editor or browser and press `Ctrl+C`. A **复制成功 / Copied to clipboard** popup appears after the clipboard write.
3. Right-click the green check in the notification area for preview, pause, language, position, duration, start at sign-in, and exit. Windows may place the icon behind the notification area's up-arrow.

The default mode matches a `Ctrl+C` shortcut with the clipboard write that follows it. Some applications delegate the clipboard write to another process or offer their own shortcuts. **All clipboard writes** is available for those cases, and for copies made through menus or buttons and screenshots. In that mode the message reads **Clipboard updated**. A screenshot app may also show its own notification.

CopyCue processes shortcut state, write timing, and the number of available clipboard formats locally. Settings are stored at `%LOCALAPPDATA%\CopyCue\settings.json`. Start at sign-in writes the executable path to the current user's Run registry key. To remove CopyCue, turn off that option if enabled, exit from the tray, and remove the extracted folder.

## Build from source

Install the .NET 10 SDK on Windows and run the packaging script. Release archives go to `dist`.

```powershell
pwsh -File .\build.ps1
```

The first command runs the logic checks. The second exercises the Windows message listener and overlay with test data. On systems that permit creating a separate window station, pass `--isolated` to run the same checks with a separate Windows clipboard.

```powershell
dotnet run --project .\checks\CopyCue.Checks
dotnet run --project .\checks\CopyCue.Checks -- --clipboard-messages
```

For a live keyboard routing check, pass `--shortcut-routing`, then press `Ctrl+C` in the test window. The clipboard write used by this check is simulated.

CopyCue uses the [MIT license](LICENSE). The portable ZIP includes the .NET redistribution notices. `SHA256SUMS.txt` contains the checksums for the packaged ZIP files.
