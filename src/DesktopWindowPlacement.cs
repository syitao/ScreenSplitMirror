using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenSplitMirror
{
    /// <summary>
    /// Windows normally creates windows launched by a secondary taskbar on the
    /// primary monitor. This manager notices such newly activated top-level
    /// windows, fits them inside the virtual desktop where the pointer is
    /// currently working, and restores their original placement when dual
    /// desktop mode stops. Moving real top-level windows (rather than drawing
    /// stand-ins) keeps taskbar grouping, dialogs and keyboard focus native.
    /// </summary>
    internal sealed class DesktopWindowPlacement : IDisposable
    {
        private readonly Rectangle allowedVirtualBounds;
        private readonly Rectangle physicalPane;
        private readonly Rectangle leftPane;
        private readonly Rectangle rightPane;
        private readonly uint ownProcessId;
        private readonly Dictionary<IntPtr, PlacementRecord> movedWindows =
            new Dictionary<IntPtr, PlacementRecord>();
        private readonly HashSet<IntPtr> preexistingWindows = new HashSet<IntPtr>();

        private IntPtr lastForeground;
        private bool lastForegroundSettled;
        private bool leftButtonWasDown;
        private IntPtr foregroundBeforeTaskbarClick;
        private Rectangle pendingTaskbarPane;
        private int pendingTaskbarUntil;
        private int nextVirtualWindowScanTick;
        private int nextAweSunScanTick;
        private int lastAweSunSeenTick;
        private Rectangle aweSunTargetPane;
        private readonly Dictionary<uint, bool> aweSunProcessCache = new Dictionary<uint, bool>();
        private IntPtr aweSunControlHwnd;
        private bool aweSunControlAutoMinimized;

        public string LastAction { get; private set; }

        public DesktopWindowPlacement(Rectangle physicalBounds, Rectangle leftBounds, Rectangle rightBounds)
        {
            physicalPane = physicalBounds;
            leftPane = leftBounds;
            rightPane = rightBounds;
            allowedVirtualBounds = Rectangle.FromLTRB(
                Math.Min(leftBounds.Left, rightBounds.Left),
                Math.Min(leftBounds.Top, rightBounds.Top),
                Math.Max(leftBounds.Right, rightBounds.Right),
                Math.Max(leftBounds.Bottom, rightBounds.Bottom));
            ownProcessId = (uint)Process.GetCurrentProcess().Id;
        }

        public int RelocatedWindowCount
        {
            get { return movedWindows.Count; }
        }

        public void Start()
        {
            preexistingWindows.Clear();
            EnumWindows(delegate(IntPtr hwnd, IntPtr parameter)
            {
                preexistingWindows.Add(hwnd);
                return true;
            }, IntPtr.Zero);
            lastForeground = GetForegroundWindow();
            lastForegroundSettled = false;
            leftButtonWasDown = (GetAsyncKeyState(LeftButton) & 0x8000) != 0;
            pendingTaskbarUntil = 0;
            nextVirtualWindowScanTick = 0;
            nextAweSunScanTick = 0;
            lastAweSunSeenTick = 0;
            aweSunTargetPane = Rectangle.Empty;
            aweSunProcessCache.Clear();
            aweSunControlHwnd = IntPtr.Zero;
            aweSunControlAutoMinimized = false;
            TrackVirtualDesktopWindows();
        }

        /// <summary>
        /// Remember a left-button press on either virtual taskbar. This lets an
        /// existing app restored by its taskbar button move into the clicked pane,
        /// while a foreground fallback caused by minimizing the active window is
        /// not mistaken for a launch.
        /// </summary>
        public void ObservePointer()
        {
            bool down = (GetAsyncKeyState(LeftButton) & 0x8000) != 0;
            if (down && !leftButtonWasDown)
            {
                NativePoint cursor;
                if (GetCursorPos(out cursor))
                {
                    Rectangle hit = leftPane.Contains(cursor.X, cursor.Y)
                        ? leftPane
                        : (rightPane.Contains(cursor.X, cursor.Y) ? rightPane : Rectangle.Empty);
                    if (!hit.IsEmpty && cursor.Y >= hit.Bottom - 64)
                    {
                        foregroundBeforeTaskbarClick = lastForeground;
                        pendingTaskbarPane = hit;
                        pendingTaskbarUntil = unchecked(Environment.TickCount + 3500);
                        LastAction = "taskbar-press:" + hit.Left;
                    }
                }
            }
            leftButtonWasDown = down;
        }

        public void Monitor(Rectangle activePane)
        {
            int now = Environment.TickCount;
            if (unchecked(now - nextVirtualWindowScanTick) >= 0)
            {
                nextVirtualWindowScanTick = unchecked(now + 300);
                TrackVirtualDesktopWindows();
            }
            if (unchecked(now - nextAweSunScanTick) >= 0)
            {
                nextAweSunScanTick = unchecked(now + 120);
                ScanAweSunWindows(activePane);
            }
            bool taskbarLaunch = pendingTaskbarUntil != 0 &&
                unchecked(now - pendingTaskbarUntil) < 0;
            IntPtr foreground = GetForegroundWindow();
            if (foreground == lastForeground && lastForegroundSettled) return;
            lastForeground = foreground;
            lastForegroundSettled = false;
            if (foreground == IntPtr.Zero || !IsWindowVisible(foreground))
            {
                LastAction = "foreground-empty-or-hidden";
                return;
            }

            uint processId;
            GetWindowThreadProcessId(foreground, out processId);
            if (processId == ownProcessId)
            {
                lastForegroundSettled = true;
                LastAction = "own-window";
                return;
            }

            // Clicking the taskbar button of the currently active window on
            // another pane minimizes it; Windows then promotes some unrelated
            // existing primary window. That fallback is not an app launch.
            if (taskbarLaunch &&
                foregroundBeforeTaskbarClick != IntPtr.Zero &&
                IsIconic(foregroundBeforeTaskbarClick))
            {
                pendingTaskbarUntil = 0;
                lastForegroundSettled = true;
                LastAction = "ignored-minimize-fallback:" + foreground.ToInt64();
                return;
            }

            if (preexistingWindows.Contains(foreground) &&
                !movedWindows.ContainsKey(foreground) &&
                !taskbarLaunch)
            {
                // Existing desktop apps may briefly become foreground when a
                // taskbar window is minimized or Alt+Tab is used. They were not
                // launched into a pane, so never drag them away from DISPLAY1.
                lastForegroundSettled = true;
                LastAction = "preexisting-window:" + foreground.ToInt64();
                return;
            }
            IntPtr owner = GetWindow(foreground, GwOwner);
            if (owner != IntPtr.Zero && HasRealVisibleOwner(owner))
            {
                lastForegroundSettled = true;
                LastAction = "owned-window";
                return;
            }

            string className = ReadClassName(foreground);
            if (IsShellOrTransientClass(className))
            {
                lastForegroundSettled = true;
                LastAction = "shell-class:" + className;
                return;
            }

            WindowPlacement placement = new WindowPlacement();
            placement.Length = (uint)Marshal.SizeOf(typeof(WindowPlacement));
            if (!GetWindowPlacement(foreground, ref placement))
            {
                lastForegroundSettled = true;
                LastAction = "placement-query-failed:" + className;
                return;
            }
            if (placement.ShowCommand == SwShowMinimized)
            {
                LastAction = "minimized:" + className;
                return;
            }

            NativeRect actual;
            if (!GetWindowRect(foreground, out actual))
            {
                lastForegroundSettled = true;
                LastAction = "rect-query-failed:" + className;
                return;
            }
            int actualWidth = actual.Right - actual.Left;
            int actualHeight = actual.Bottom - actual.Top;
            if (actualWidth < 120 || actualHeight < 60)
            {
                LastAction = "too-small:" + className;
                return;
            }

            // Already on one of the virtual screens: native placement was correct.
            // Use the window center because DWM maximized windows include an
            // invisible resize border that can cross the monitor boundary by a
            // few pixels even though the window belongs to DISPLAY1.
            int actualCenterX = (actual.Left + actual.Right) / 2;
            if (actualCenterX >= allowedVirtualBounds.Left &&
                actualCenterX < allowedVirtualBounds.Right)
            {
                if (movedWindows.ContainsKey(foreground))
                {
                    LastAction = "placed:" + className + ":hwnd=" + foreground.ToInt64() +
                        ":rect=" + actual.Left + "," + actual.Top + ":" + actualWidth + "x" + actualHeight;
                }
                else if (!preexistingWindows.Contains(foreground))
                {
                    // Some apps remember the last monitor and relaunch there
                    // natively. Track them too so stopping dual mode still puts
                    // every newly opened window back on DISPLAY1.
                    Rectangle sourcePane = actualCenterX < rightPane.Left ? leftPane : rightPane;
                    bool nativeMaximized = placement.ShowCommand == SwShowMaximized;
                    NativeRect sourceNormal = nativeMaximized ? placement.NormalPosition : actual;
                    NativeRect restore = new NativeRect
                    {
                        Left = physicalPane.Left + (sourceNormal.Left - sourcePane.Left),
                        Top = physicalPane.Top + (sourceNormal.Top - sourcePane.Top),
                        Right = physicalPane.Left + (sourceNormal.Right - sourcePane.Left),
                        Bottom = physicalPane.Top + (sourceNormal.Bottom - sourcePane.Top)
                    };
                    movedWindows[foreground] = new PlacementRecord
                    {
                        WasMaximized = nativeMaximized,
                        OriginalNormal = restore
                    };
                    LastAction = "tracked-native:" + className + ":hwnd=" + foreground.ToInt64() +
                        ":pane=" + sourcePane.Left;
                }
                else
                {
                    LastAction = "already-on-virtual:" + className;
                }
                if (taskbarLaunch) pendingTaskbarUntil = 0;
                lastForegroundSettled = true;
                return;
            }

            // The launch went to DISPLAY1 (behind the physical viewer). Use the
            // window's restored size for maximized apps so it can still fit the
            // narrower virtual pane.
            NativeRect desired = actual;
            bool wasMaximized = placement.ShowCommand == SwShowMaximized;
            if (wasMaximized)
            {
                desired = placement.NormalPosition;
                ShowWindow(foreground, SwRestore);
            }

            int desiredWidth = Math.Max(120, desired.Right - desired.Left);
            int desiredHeight = Math.Max(60, desired.Bottom - desired.Top);
            const int TopInset = 48;      // keep the native overlay strip clear
            const int SideInset = 8;
            const int BottomInset = 8;
            Rectangle targetPane = taskbarLaunch ? pendingTaskbarPane : activePane;
            int usableWidth = Math.Max(120, targetPane.Width - SideInset * 2);
            int usableHeight = Math.Max(60, targetPane.Height - TopInset - BottomInset);
            int width = Math.Min(desiredWidth, usableWidth);
            int height = Math.Min(desiredHeight, usableHeight);
            int x = targetPane.Left + SideInset + (usableWidth - width) / 2;
            int y = targetPane.Top + TopInset + (usableHeight - height) / 2;

            if (!SetWindowPos(
                    foreground,
                    IntPtr.Zero,
                    x,
                    y,
                    width,
                    height,
                    SwpNoZOrder | SwpNoActivate))
            {
                LastAction = "set-window-pos-failed:" + className + ":" + Marshal.GetLastWin32Error();
                return;
            }

            movedWindows[foreground] = new PlacementRecord
            {
                WasMaximized = wasMaximized,
                OriginalNormal = wasMaximized ? placement.NormalPosition : actual
            };
            LastAction = "moved:" + className + ":hwnd=" + foreground.ToInt64() +
                ":from=" + actual.Left + "," + actual.Top + ":" +
                "to=" + x + "," + y + ":" + width + "x" + height;
            pendingTaskbarUntil = 0;
            lastForegroundSettled = true;
        }

        /// <summary>
        /// Windows can remain on the virtual outputs after an older build exits
        /// or after an abnormal termination, and some background applications
        /// create their main UI without ever becoming the foreground window.
        /// A foreground-only hook never sees those windows, so periodically
        /// enroll every visible application window that is actually on one of
        /// the virtual panes. On exit each enrolled window is mapped back to
        /// the physical monitor, even if it was not moved there by this run.
        /// </summary>
        private void TrackVirtualDesktopWindows()
        {
            List<IntPtr> candidates = new List<IntPtr>();
            EnumWindows(delegate(IntPtr hwnd, IntPtr parameter)
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                uint processId;
                GetWindowThreadProcessId(hwnd, out processId);
                if (processId == ownProcessId) return true;

                string className = ReadClassName(hwnd);
                if (IsShellOrTransientClass(className)) return true;
                int style = GetWindowLong(hwnd, GwlStyle);
                if ((style & WsChild) != 0) return true;
                if (IsCloakedWindow(hwnd)) return true;

                NativeRect actual;
                if (!GetWindowRect(hwnd, out actual)) return true;
                int width = actual.Right - actual.Left;
                int height = actual.Bottom - actual.Top;
                if (width < 120 || height < 60) return true;
                int centerX = (actual.Left + actual.Right) / 2;
                int centerY = (actual.Top + actual.Bottom) / 2;
                if (!allowedVirtualBounds.Contains(centerX, centerY)) return true;
                if (!movedWindows.ContainsKey(hwnd)) candidates.Add(hwnd);
                return true;
            }, IntPtr.Zero);

            foreach (IntPtr hwnd in candidates)
            {
                WindowPlacement placement = new WindowPlacement();
                placement.Length = (uint)Marshal.SizeOf(typeof(WindowPlacement));
                if (!GetWindowPlacement(hwnd, ref placement)) continue;
                if (placement.ShowCommand == SwShowMinimized) continue;

                NativeRect actual;
                if (!GetWindowRect(hwnd, out actual)) continue;
                bool wasMaximized = placement.ShowCommand == SwShowMaximized;
                NativeRect sourceRect = wasMaximized ? placement.NormalPosition : actual;
                int centerX = (actual.Left + actual.Right) / 2;
                Rectangle sourcePane = centerX < rightPane.Left ? leftPane : rightPane;
                NativeRect target = MapVirtualRectToPhysical(sourceRect, sourcePane);

                movedWindows[hwnd] = new PlacementRecord
                {
                    WasMaximized = wasMaximized,
                    OriginalNormal = target
                };
                string className = ReadClassName(hwnd);
                LastAction = "tracked-virtual:" + className + ":hwnd=" + hwnd.ToInt64() +
                    ":pane=" + sourcePane.Left +
                    ":target=" + target.Left + "," + target.Top + ":" +
                    (target.Right - target.Left) + "x" + (target.Bottom - target.Top);
            }
        }

        private NativeRect MapVirtualRectToPhysical(NativeRect source, Rectangle sourcePane)
        {
            int width = Math.Min(
                physicalPane.Width,
                Math.Max(120, source.Right - source.Left));
            int height = Math.Min(
                physicalPane.Height,
                Math.Max(60, source.Bottom - source.Top));
            int x = physicalPane.Left + (source.Left - sourcePane.Left);
            int y = physicalPane.Top + (source.Top - sourcePane.Top);
            x = Math.Max(physicalPane.Left, Math.Min(x, physicalPane.Right - width));
            y = Math.Max(physicalPane.Top, Math.Min(y, physicalPane.Bottom - height));
            return new NativeRect
            {
                Left = x,
                Top = y,
                Right = x + width,
                Bottom = y + height
            };
        }

        private static bool IsCloakedWindow(IntPtr hwnd)
        {
            try
            {
                int cloaked;
                if (DwmGetWindowAttribute(
                        hwnd,
                        DwmwaCloaked,
                        out cloaked,
                        Marshal.SizeOf(typeof(int))) == 0)
                {
                    return cloaked != 0;
                }
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
            return false;
        }

        /// <summary>
        /// AweSun creates its main Flutter UI and remote-screen viewer through
        /// Windows that may be shown without becoming foreground. A foreground
        /// hook alone therefore misses them. Poll for the process's real visible
        /// top-level windows and place each on the virtual pane where AweSun was
        /// opened. The numeric-titled Flutter remote viewer fills that pane.
        /// </summary>
        private void ScanAweSunWindows(Rectangle activePane)
        {
            List<AweSunCandidate> candidates = new List<AweSunCandidate>();
            EnumWindows(delegate(IntPtr hwnd, IntPtr parameter)
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                uint processId;
                GetWindowThreadProcessId(hwnd, out processId);
                if (processId == ownProcessId) return true;

                string className = ReadClassName(hwnd);
                if (!IsAweSunClass(className) && !IsAweSunProcess(processId)) return true;
                int style = GetWindowLong(hwnd, GwlStyle);
                if ((style & WsChild) != 0) return true;

                NativeRect rect;
                if (!GetWindowRect(hwnd, out rect)) return true;
                int width = rect.Right - rect.Left;
                int height = rect.Bottom - rect.Top;
                if (width < 120 || height < 60) return true;
                int centerX = (rect.Left + rect.Right) / 2;
                if (centerX >= allowedVirtualBounds.Left &&
                    centerX < allowedVirtualBounds.Right)
                {
                    return true;
                }

                candidates.Add(new AweSunCandidate
                {
                    Hwnd = hwnd,
                    ClassName = className,
                    Title = ReadWindowTitle(hwnd),
                    Actual = rect
                });
                return true;
            }, IntPtr.Zero);

            if (candidates.Count == 0)
            {
                if (aweSunControlAutoMinimized &&
                    aweSunControlHwnd != IntPtr.Zero &&
                    IsWindow(aweSunControlHwnd) &&
                    IsIconic(aweSunControlHwnd))
                {
                    // The remote viewer closed: bring the AweSun control panel
                    // back to the boundary-spanning position selected earlier.
                    ShowWindow(aweSunControlHwnd, SwRestore);
                    aweSunControlAutoMinimized = false;
                }
                if (lastAweSunSeenTick != 0 &&
                    unchecked(Environment.TickCount - lastAweSunSeenTick) > 8000)
                {
                    aweSunTargetPane = Rectangle.Empty;
                    lastAweSunSeenTick = 0;
                }
                return;
            }

            lastAweSunSeenTick = Environment.TickCount;
            if (aweSunTargetPane.IsEmpty) aweSunTargetPane = activePane;
            bool hasRemoteViewer = false;
            foreach (AweSunCandidate candidate in candidates)
            {
                if (IsAweSunRemoteViewer(candidate)) hasRemoteViewer = true;
                MoveAweSunWindow(candidate, aweSunTargetPane);
            }
            if (hasRemoteViewer)
            {
                // The native remote picture has the whole selected pane. The
                // 1000 px Flutter control panel would otherwise show as a strip
                // across the boundary, so tuck it away until the session ends.
                if (aweSunControlHwnd == IntPtr.Zero)
                {
                    foreach (AweSunCandidate candidate in candidates)
                    {
                        if (candidate.ClassName == "FLUTTER_RUNNER_WIN32_WINDOW")
                        {
                            aweSunControlHwnd = candidate.Hwnd;
                            break;
                        }
                    }
                }
                if (aweSunControlHwnd != IntPtr.Zero &&
                    IsWindow(aweSunControlHwnd) &&
                    IsWindowVisible(aweSunControlHwnd) &&
                    !IsIconic(aweSunControlHwnd))
                {
                    ShowWindow(aweSunControlHwnd, SwMinimize);
                    aweSunControlAutoMinimized = true;
                }
            }
        }

        private void MoveAweSunWindow(AweSunCandidate candidate, Rectangle targetPane)
        {
            WindowPlacement placement = new WindowPlacement();
            placement.Length = (uint)Marshal.SizeOf(typeof(WindowPlacement));
            if (!GetWindowPlacement(candidate.Hwnd, ref placement)) return;
            if (placement.ShowCommand == SwShowMinimized) return;

            bool wasMaximized = placement.ShowCommand == SwShowMaximized;
            NativeRect desired = wasMaximized ? placement.NormalPosition : candidate.Actual;
            if (wasMaximized) ShowWindow(candidate.Hwnd, SwRestore);

            bool fillPane = IsAweSunRemoteViewer(candidate);
            bool isControlPanel = candidate.ClassName == "FLUTTER_RUNNER_WIN32_WINDOW";
            const int TopInset = 48;
            const int SideInset = 8;
            const int BottomInset = 8;
            int usableWidth = Math.Max(120, targetPane.Width - SideInset * 2);
            int usableHeight = Math.Max(60, targetPane.Height - TopInset - BottomInset);
            int desiredWidth = Math.Max(120, desired.Right - desired.Left);
            int desiredHeight = Math.Max(60, desired.Bottom - desired.Top);
            int width = fillPane ? usableWidth : Math.Min(desiredWidth, usableWidth);
            int height = fillPane ? usableHeight : Math.Min(desiredHeight, usableHeight);
            int x = targetPane.Left + SideInset + (usableWidth - width) / 2;
            int y = targetPane.Top + TopInset + (usableHeight - height) / 2;
            if (isControlPanel && desiredWidth > targetPane.Width)
            {
                // AweSun's control panel enforces a 1000 px minimum width. On
                // an 800 px virtual pane that would clip the right-side actions.
                // Let this single control window span the boundary: it remains
                // completely visible as a continuous native window on the
                // physical composite while the remote viewer itself fills one
                // pane. Align it to the outside of the clicked pane.
                width = Math.Min(desiredWidth, allowedVirtualBounds.Width);
                height = Math.Min(desiredHeight, targetPane.Height);
                x = targetPane.Left == rightPane.Left
                    ? allowedVirtualBounds.Right - width
                    : allowedVirtualBounds.Left;
                y = targetPane.Top + Math.Max(0, (targetPane.Height - height) / 2);
            }

            if (!SetWindowPos(
                    candidate.Hwnd,
                    IntPtr.Zero,
                    x,
                    y,
                    width,
                    height,
                    SwpNoZOrder | SwpNoActivate | SwpShowWindow))
            {
                return;
            }
            // A remote-screen Flutter child is allowed to maximize on the
            // selected virtual display. The 1000 px minimum control panel is
            // deliberately kept as the boundary-spanning normal window above.
            if (fillPane) ShowWindow(candidate.Hwnd, SwMaximize);

            movedWindows[candidate.Hwnd] = new PlacementRecord
            {
                WasMaximized = wasMaximized,
                OriginalNormal = wasMaximized ? placement.NormalPosition : candidate.Actual
            };
            if (isControlPanel) aweSunControlHwnd = candidate.Hwnd;
            LastAction = "moved-aweSun:" + candidate.ClassName + ":hwnd=" + candidate.Hwnd.ToInt64() +
                ":rect=" + x + "," + y + ":" + width + "x" + height +
                (fillPane ? ":remote-viewer-maximized" :
                    (isControlPanel && desiredWidth > targetPane.Width ? ":control-span" : ""));
            lastForegroundSettled = false;
        }

        private static bool IsAweSunRemoteViewer(AweSunCandidate candidate)
        {
            return IsNumericTitle(candidate.Title) &&
                (candidate.ClassName == "FlutterMultiWindow" ||
                 candidate.ClassName == "ORAY_FLUTTER_VIEW_CONTAINER");
        }

        private bool IsAweSunProcess(uint processId)
        {
            bool result;
            if (aweSunProcessCache.TryGetValue(processId, out result)) return result;
            result = false;
            try
            {
                string name = Process.GetProcessById((int)processId).ProcessName;
                result =
                    name.IndexOf("AweSun", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Sunlogin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Oray", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
            }
            aweSunProcessCache[processId] = result;
            return result;
        }

        private static bool IsAweSunClass(string className)
        {
            return className == "FlutterMultiWindow" ||
                   className == "FLUTTER_RUNNER_WIN32_WINDOW" ||
                   className == "ORAY_FLUTTER_VIEW_CONTAINER";
        }

        private static bool IsNumericTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return false;
            for (int i = 0; i < title.Length; i++)
            {
                if (title[i] < '0' || title[i] > '9') return false;
            }
            return true;
        }

        private static string ReadWindowTitle(IntPtr hwnd)
        {
            StringBuilder builder = new StringBuilder(256);
            GetWindowText(hwnd, builder, builder.Capacity);
            return builder.ToString();
        }

        public void RestoreAll()
        {
            foreach (KeyValuePair<IntPtr, PlacementRecord> pair in movedWindows)
            {
                IntPtr hwnd = pair.Key;
                if (!IsWindow(hwnd)) continue;
                PlacementRecord record = pair.Value;
                // A window maximized on a virtual monitor stays maximized on
                // that monitor even if SetWindowPos is given coordinates on
                // DISPLAY1. Restore both minimized and maximized windows first,
                // then move the real normal window back to its saved rectangle.
                if (IsIconic(hwnd) || IsZoomed(hwnd)) ShowWindow(hwnd, SwRestore);
                NativeRect original = record.OriginalNormal;
                SetWindowPos(
                    hwnd,
                    IntPtr.Zero,
                    original.Left,
                    original.Top,
                    Math.Max(120, original.Right - original.Left),
                    Math.Max(60, original.Bottom - original.Top),
                    SwpNoActivate | SwpShowWindow);
                if (record.WasMaximized) ShowWindow(hwnd, SwMaximize);
            }
            movedWindows.Clear();
            lastForeground = IntPtr.Zero;
            lastForegroundSettled = false;
        }

        public void Dispose()
        {
            RestoreAll();
        }

        private static bool IsShellOrTransientClass(string className)
        {
            switch (className)
            {
                case "Progman":
                case "WorkerW":
                case "Shell_TrayWnd":
                case "Shell_SecondaryTrayWnd":
                case "DV2ControlHost":
                case "#32768":
                case "ForegroundStaging":
                case "MultitaskingViewFrame":
                case "ApplicationManager_ImmersiveShellWindow":
                case "Windows.UI.Core.CoreWindow":
                case "SysShadow":
                case "tooltips_class32":
                    return true;
                default:
                    return false;
            }
        }

        private static string ReadClassName(IntPtr hwnd)
        {
            StringBuilder builder = new StringBuilder(128);
            GetClassName(hwnd, builder, builder.Capacity);
            return builder.ToString();
        }

        private static bool HasRealVisibleOwner(IntPtr owner)
        {
            if (!IsWindowVisible(owner)) return false;
            NativeRect rect;
            if (!GetWindowRect(owner, out rect)) return false;
            // Delphi/VCL main forms are owned by a zero-sized TApplication
            // helper. That is not a dialog owner and must not prevent placement.
            return rect.Right - rect.Left >= 40 && rect.Bottom - rect.Top >= 20;
        }

        private sealed class PlacementRecord
        {
            public bool WasMaximized;
            public NativeRect OriginalNormal;
        }

        private sealed class AweSunCandidate
        {
            public IntPtr Hwnd;
            public string ClassName;
            public string Title;
            public NativeRect Actual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowPlacement
        {
            public uint Length;
            public uint Flags;
            public uint ShowCommand;
            public NativePoint MinimizedPosition;
            public NativePoint MaximizedPosition;
            public NativeRect NormalPosition;
        }

        private const uint GwOwner = 4;
        private const int GwlStyle = -16;
        private const int DwmwaCloaked = 14;
        private const int WsChild = 0x40000000;
        private const int LeftButton = 0x01;
        private const int SwShowMinimized = 2;
        private const int SwMinimize = 6;
        private const int SwShowMaximized = 3;
        private const int SwRestore = 9;
        private const int SwMaximize = 3;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpShowWindow = 0x0040;

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsZoomed(IntPtr hwnd);

        private delegate bool EnumWindowsDelegate(IntPtr hwnd, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsDelegate callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int capacity);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int capacity);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr hwnd,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hwnd, int command);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(
            IntPtr hwnd,
            int attribute,
            out int value,
            int size);
    }
}
