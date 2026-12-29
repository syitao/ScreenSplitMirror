# SreenSplit (ScreenSplitMirror) v1.0.0

Release date: 2026-12-29

## Highlights

- Composites two independent virtual Windows desktops side by side on one physical display.
- Each desktop has its own taskbar, application windows, desktop icons, focus, and native mouse and keyboard input.
- Applications can be brought into the clicked pane from its taskbar and are restored to the physical primary display on Stop or Exit.
- Startup and runtime scans enroll existing windows stranded on a virtual display, fixing cases where an interface was visible only while split mode was running and disappeared after exit.
- Creating a new item through the desktop right-click menu displays only Explorer's native icon instead of an additional mirrored copy.
- Explorer desktop items assigned to a virtual monitor are relocated to free icon positions on the physical primary desktop when split mode stops or exits.
- The shortcut is named **分屏助手** on Chinese Windows and **SreenSplit** on English Windows.
- First-time installation requests administrator approval through an explicit UAC prompt. It never elevates silently and does not install or stop AweSun/Sunlogin services.
- The project source and bundled third-party components are distributed under the MIT License.

## Files

- `ScreenSplitMirror-v1.0.0-win-x64.zip`: offline installer package for another Windows x64 computer.
- `ScreenSplitMirror-v1.0.0-source.zip`: complete source archive for GitHub/Gitee Release attachment or archival.
- `SHA256SUMS.txt` and the per-file `.sha256` files: SHA-256 verification values.

## Requirements on another computer

- Windows 10 or Windows 11 x64.
- The validated physical layout is `1600×900`. The program requires two extended displays with the same height as the physical display and widths that add up to the physical display width. The bundled Virtual Display Driver creates the two `800×900` virtual displays.
- First-time virtual display driver installation requires administrator approval. If Windows requests a restart or display re-enumeration, restart before launching SreenSplit.
- Installation and operation do not require an Internet connection. The offline package includes the application, SharpDX, Virtual Display Driver `25.7.23`, and nefcon `1.17.40`.

## Offline installation

1. Extract the entire `ScreenSplitMirror-v1.0.0-win-x64.zip` archive to a local folder. Do not run it from inside the ZIP preview.
2. Double-click `install.cmd` and approve the User Account Control prompt.
3. After installation, launch **分屏助手** on Chinese Windows or **SreenSplit** on English Windows from the desktop shortcut.
4. Each virtual desktop has a top toolbar with Stop and Exit controls.

PowerShell users can also run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -CreateDesktopShortcut
```

## Known boundaries

- The validated layout is fixed at `1600×900 = 800×900 + 800×900 @ 60Hz`. Other resolutions have not been accepted as release-tested configurations.
- UAC secure desktop, the lock screen, and some exclusive full-screen games are outside ordinary desktop capture.
- Driver installation, physical reboot behavior, and final rendering on the target computer must be validated on that computer. A successful source build or test on the development machine is not proof that another machine has already completed installation.
- The project is licensed under MIT. See `LICENSE`; third-party license texts are included with the package.
