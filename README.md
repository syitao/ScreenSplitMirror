[English](README.md) | [简体中文](README.zh-CN.md)

# SreenSplit (ScreenSplitMirror)

SreenSplit displays two independent Windows desktops side by side on one physical monitor and lets you operate each desktop with native Windows input.

The validated display layout is a physical `1600×900` monitor:

- The physical monitor shows the full composited view.
- The left virtual desktop is `800×900`.
- The right virtual desktop is `800×900`.

Windows display identifiers such as `\\.\DISPLAY14` and `\\.\DISPLAY15` are assigned by Windows and may change between boots. Both virtual desktops have their own taskbar, wallpaper, windows, focus, and hover state. One physical mouse and keyboard operate only the desktop under the pointer or with current focus; input on one side is not replayed on the other. The two desktops are extended display surfaces inside the same Windows logon session, not isolated user accounts.

## How it works

- **Virtual display backend:** Virtual Display Driver `25.7.23` (driver version `11.30.4.434`) creates two extended `800×900 @ 60Hz` displays.
- **GPU composition:** DXGI Desktop Duplication captures frames from both virtual desktops. Direct3D 11 composites them side by side into a full-screen viewer on the physical display at approximately 60 frames per second.
- **Native mouse input:** The real Windows pointer is moved into and confined to the combined virtual-desktop area. Windows handles movement, hover, clicks, double-clicks, right-click menus, menu tracking, dragging, wheel input, and mouse capture natively. A topmost, click-through cursor shadow is drawn on the physical viewer to show the real pointer shape and mapped position.
- **Native keyboard input:** Keyboard input is delivered by Windows to the focused window on the active virtual desktop. Clicking a desktop leaves subsequent keyboard focus and input there.
- **Application window placement:** Some applications launched from a secondary taskbar are still created on the primary desktop by Windows. SreenSplit detects newly activated windows and the pane whose taskbar was clicked, moves the real window into that pane, and fits it within `800×900`. Existing pinned applications can also be brought into the clicked pane from its taskbar button. When dual-desktop mode stops or exits, windows controlled by the program return to the physical primary display and the pointer is mapped back.
- **Dual desktop icon layer:** Windows normally draws desktop icons only on the primary display. SreenSplit enumerates per-user and public desktop items and draws transparent icon layers on both virtual desktops. Single-click selects an item, double-click launches the real Shell item, and file changes trigger automatic refresh. If a file is created through the native desktop right-click menu on a virtual display, Explorer owns that native icon on the originating pane; the mirror layers skip the same item to avoid duplicates. On Stop or Exit, the program moves Explorer's desktop item to a free icon slot on the physical primary desktop so it remains visible after leaving split mode.
- **AweSun support:** AweSun Flutter windows are discovered directly instead of relying only on foreground-window changes. Its main control panel can span the virtual split area. Numeric-titled `FlutterMultiWindow` remote viewers fill the selected virtual desktop, while the control panel is minimized for the session and restored afterward.
- **Safe restoration and single instance:** Before exit, minimized and maximized states are cleared, then real windows are moved back to the physical primary display. A startup and runtime scan also enrolls visible application windows already located on the virtual displays, including windows left behind by an older build or abnormal exit, so they are restored rather than stranded on an invisible extended display. Only one instance is allowed per user session, preventing duplicate viewers and toolbars.
- **System language:** The control window title is fixed as `ScreenSplitMirror Control`. Window text, toolbar buttons, dialogs, and error messages follow the Windows display language and automatically use Simplified Chinese or English. Override temporarily with `SCREENSPLITMIRROR_UI_LANGUAGE=zh-CN` or `en-US`.

These are real native windows and input paths. The program does not duplicate clicks to both sides or paint simulated menus.

## Usage

1. For a release archive, extract the complete ZIP first, then double-click `install.cmd`. The first driver installation requests administrator approval through UAC. PowerShell users can also run `.\install.ps1 -CreateDesktopShortcut`. If the driver is already ready, `.\install.ps1 -SkipDriver -CreateDesktopShortcut` only updates the current user's application files and shortcuts.
2. Start **分屏助手** on Chinese Windows or **SreenSplit** on English Windows from the desktop or Start menu. The program enters dual-desktop mode automatically.
3. Each virtual desktop has a small native toolbar at its top edge:
   - **Stop / 停止:** leaves dual-desktop viewing, restores windows and the pointer to the physical desktop, and shows the control window.
   - **Exit / 退出:** restores windows and the pointer, then exits the program.
4. Start it again to re-enter dual-desktop mode. The installer does not install, stop, or modify AweSun/Sunlogin services or drivers.

Runtime status is written to `%LOCALAPPDATA%\ScreenSplitMirror\status.txt`, including state, physical and virtual coordinates, GPU, FPS, frame count, and the latest window-placement result.

## Verified scenarios

- One independent desktop is shown on each side of the physical screen, with a separate taskbar on each.
- Launching File Explorer from the left taskbar places its real window inside the left `800×900` pane without covering the right pane.
- Launching Microsoft Edge from the right taskbar places it inside the right pane. Existing applications invoked from that taskbar move to the right pane as well.
- Moving the pointer over either desktop produces native hover behavior only on that desktop.
- Right-click desktop menus and submenus such as View → Large icons operate only on the originating desktop.
- Native title-bar dragging follows the pointer continuously inside a pane.
- Mouse-wheel scrolling in the right browser does not move the left window.
- Typing in the right browser address bar affects only the focused control on the right.
- Clicking the active window's taskbar button on the other side performs the normal minimize operation without pulling an unrelated background window into split mode.
- Both panes display the shared desktop shortcut set; selection is local to a pane, and double-clicking Google Chrome opens a real browser window in that pane.
- AweSun's main control panel can be shown across the virtual split area; its normal UI and numeric remote viewer use different placement rules.
- On Chinese Windows the control UI uses Chinese. With `en-US`, toolbar buttons, prompts, and control-window text switch to English.
- A window maximized on a virtual desktop is restored to the physical primary monitor when exiting, instead of leaving the desktop icons visible with all application windows missing.
- A second launch exits immediately and does not create duplicate viewers or toolbars.
- **Stop** and **Exit** both restore the physical pointer, close the icon and toolbar windows on both virtual desktops, and return real application windows to the primary monitor.
- Creating a new text document through the native virtual-desktop right-click menu shows only one Explorer icon rather than an additional mirrored copy. After Stop or Exit, that icon is relocated to a free position on the physical primary desktop.
- Visible application windows left on a virtual display before startup are enrolled for restoration and return to the physical monitor when dual-desktop mode ends.

## Boundaries and limitations

- The validated layout is fixed at `1600×900 = 800×900 + 800×900 @ 60Hz`. The virtual displays must be extended, have the same height as the physical display, and have widths that add up to the physical display width.
- SreenSplit does not create a second Windows logon session. Both desktops share the same user files, processes, account, and system settings; only display surfaces, input focus, and window positions are separated.
- UAC secure desktop, the lock screen, and some exclusive full-screen games are outside ordinary desktop capture and input handling and may remain on the physical primary display.
- Normal desktop applications, browsers, File Explorer, and built-in Windows programs use native windows and input. Mouse-capture support for custom drivers or exclusive-input applications depends on the application itself.
- AweSun's control panel enforces a minimum width of roughly `1000 px`, so it intentionally spans the boundary between the two `800 px` panes to stay fully visible. Its remote viewer occupies one pane. Future AweSun versions that change process or window classes may require a new placement rule.

## What the installer does

`install.ps1`:

- verifies the Virtual Display Driver archive checksum, signatures, and version, and installs `25.7.23` only when needed;
- places `config/vdd_settings.xml` in `C:\VirtualDisplayDriver\` and configures `VDDPATH`;
- copies the application and SharpDX runtime files from `dist\` to `%LOCALAPPDATA%\Programs\ScreenSplitMirror\`;
- creates the Start menu shortcut, named **分屏助手** on Chinese Windows and **SreenSplit** on English Windows;
- creates the desktop shortcut when `-CreateDesktopShortcut` is supplied;
- removes legacy shortcuts from older names.

The installer requests administrator permission only through an explicit UAC prompt. It does not elevate silently.

## Build

Build with the .NET Framework 4.x `csc.exe` included in Windows:

```powershell
.\build.ps1
```

The output in `dist\` contains `ScreenSplitMirror.exe` and four SharpDX DLLs.

Generate the offline installer archive, complete source archive, and SHA-256 checksums:

```powershell
.\release.ps1 -Version 1.0.0
```

The generated files in `release\` are:

- `ScreenSplitMirror-v1.0.0-win-x64.zip`: offline installer package for another Windows x64 computer; extract it and run `install.cmd`;
- `ScreenSplitMirror-v1.0.0-source.zip`: complete source archive for a GitHub/Gitee repository or Release attachment;
- `SHA256SUMS.txt` and per-archive `.sha256` files.

## Requirements

- Windows 10 or Windows 11 x64.
- A physical display configured for the validated `1600×900` layout, with the bundled Virtual Display Driver creating two `800×900` virtual displays.
- Administrator approval for first-time virtual display driver installation.
- No network connection is required after downloading the release package. The offline ZIP includes the application, SharpDX, Virtual Display Driver `25.7.23`, and nefcon `1.17.40`.

## Third-party components

- SharpDX `4.2.0` (MIT) — `LICENSE-SharpDX.txt`
- Virtual Display Driver `25.7.23` (MIT, VirtualDrivers / MikeTheTech)
- nefcon `v1.17.40` (MIT, Nefarius Software Solutions, used to install the signed driver)

See `THIRD_PARTY_NOTICES.md` and the bundled `LICENSE-*.txt` files for source links and full notices.

## License

This project is released under the MIT License. See [LICENSE](LICENSE) for the full text. Bundled third-party components are also MIT-licensed; their copyright notices and license texts are shipped in `LICENSE-*.txt` and `THIRD_PARTY_NOTICES.md`.

