@echo off
setlocal
echo ScreenSplitMirror installer
echo.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -CreateDesktopShortcut
if errorlevel 1 (
    echo.
    echo Installation failed. Review the message above.
    pause
    exit /b 1
)
echo.
echo Installation complete. Launch the new shortcut from the desktop.
pause
endlocal
