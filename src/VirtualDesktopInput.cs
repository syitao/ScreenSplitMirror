using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenSplitMirror
{
    /// <summary>
    /// Routes the real Windows pointer onto the two virtual desktops and draws a
    /// synchronized cursor proxy on the physical-screen viewer. Because the
    /// pointer and all mouse messages are native, hover, submenus, drag, wheel,
    /// double-click and taskbar activation behave exactly like a physical monitor.
    /// </summary>
    internal sealed class VirtualDesktopInput : IDisposable
    {
        private readonly Rectangle physicalBounds;
        private readonly Rectangle leftBounds;
        private readonly Rectangle rightBounds;
        private readonly Rectangle allowedBounds;
        private readonly CursorOverlayForm cursorOverlay;
        private readonly Timer cursorTimer;
        private readonly DesktopWindowPlacement windowPlacement;
        private bool active;
        private bool disposed;

        public VirtualDesktopInput(
            Rectangle physicalBounds,
            Rectangle leftBounds,
            Rectangle rightBounds)
        {
            this.physicalBounds = physicalBounds;
            this.leftBounds = leftBounds;
            this.rightBounds = rightBounds;

            allowedBounds = Rectangle.FromLTRB(
                Math.Min(leftBounds.Left, rightBounds.Left),
                Math.Min(leftBounds.Top, rightBounds.Top),
                Math.Max(leftBounds.Right, rightBounds.Right),
                Math.Max(leftBounds.Bottom, rightBounds.Bottom));

            cursorOverlay = new CursorOverlayForm();
            windowPlacement = new DesktopWindowPlacement(physicalBounds, leftBounds, rightBounds);
            cursorTimer = new Timer();
            cursorTimer.Interval = 10;
            cursorTimer.Tick += CursorTimer_Tick;
        }

        public void Start()
        {
            if (disposed) throw new ObjectDisposedException("VirtualDesktopInput");
            if (active) return;

            active = true;
            cursorOverlay.Show();
            windowPlacement.Start();

            NativePoint pointer;
            if (!GetCursorPos(out pointer))
            {
                pointer.X = physicalBounds.Left + physicalBounds.Width / 2;
                pointer.Y = physicalBounds.Top + physicalBounds.Height / 2;
            }

            if (!IsWithinAllowed(pointer))
            {
                int targetX;
                int targetY;
                if (TryMapPhysicalToVirtual(pointer.X, pointer.Y, out targetX, out targetY))
                {
                    SetCursorPos(targetX, targetY);
                }
            }

            ApplyPointerClip();
            cursorTimer.Start();
            UpdateCursorOverlay();
        }

        public void Stop()
        {
            if (!active) return;
            active = false;
            cursorTimer.Stop();
            windowPlacement.RestoreAll();

            // Release the confinement before restoring the pointer to the
            // physical desktop, otherwise Windows clamps it back to the clip.
            ReleaseClipCursor(IntPtr.Zero);
            cursorOverlay.Hide();

            NativePoint pointer;
            if (GetCursorPos(out pointer))
            {
                int physicalX;
                int physicalY;
                if (TryMapVirtualToPhysical(pointer.X, pointer.Y, out physicalX, out physicalY))
                {
                    SetCursorPos(physicalX, physicalY);
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Stop();
            cursorTimer.Dispose();
            cursorOverlay.Close();
            cursorOverlay.Dispose();
        }

        public string DescribePointer()
        {
            NativePoint p;
            if (!GetCursorPos(out p)) return "unknown";
            return p.X + "," + p.Y;
        }

        public string DescribePlacement()
        {
            return windowPlacement.LastAction ?? "idle";
        }

        private void CursorTimer_Tick(object sender, EventArgs e)
        {
            if (!active) return;

            ApplyPointerClip();

            NativePoint pointer;
            if (!GetCursorPos(out pointer)) return;

            // ClipCursor should normally prevent this. If another foreground
            // program resets the clip, immediately bring the pointer back into
            // the virtual desktop union instead of leaving it on DISPLAY1.
            if (!IsWithinAllowed(pointer))
            {
                int recoveredX = pointer.X < allowedBounds.Left
                    ? leftBounds.Left
                    : (pointer.X >= allowedBounds.Right
                        ? rightBounds.Right - 1
                        : Math.Max(leftBounds.Left, Math.Min(rightBounds.Right - 1, pointer.X)));
                int recoveredY = Math.Max(allowedBounds.Top, Math.Min(allowedBounds.Bottom - 1, pointer.Y));
                SetCursorPos(recoveredX, recoveredY);
                pointer.X = recoveredX;
                pointer.Y = recoveredY;
            }

            Rectangle activePane = leftBounds.Contains(pointer.X, pointer.Y)
                ? leftBounds
                : rightBounds;
            windowPlacement.ObservePointer();
            windowPlacement.Monitor(activePane);

            int physicalX;
            int physicalY;
            if (TryMapVirtualToPhysical(pointer.X, pointer.Y, out physicalX, out physicalY))
            {
                UpdateCursorOverlay();
            }
        }

        private void UpdateCursorOverlay()
        {
            NativePoint pointer;
            if (!GetCursorPos(out pointer)) return;

            int physicalX;
            int physicalY;
            if (!TryMapVirtualToPhysical(pointer.X, pointer.Y, out physicalX, out physicalY)) return;

            CursorInfo info = new CursorInfo();
            info.Size = Marshal.SizeOf(typeof(CursorInfo));
            if (GetCursorInfo(ref info) && (info.Flags & CursorShowing) != 0 && info.Cursor != IntPtr.Zero)
            {
                cursorOverlay.SetCursor(info.Cursor, new Point(physicalX, physicalY));
            }
            else
            {
                cursorOverlay.UpdatePosition(new Point(physicalX, physicalY));
            }
        }

        private bool IsWithinAllowed(NativePoint point)
        {
            return allowedBounds.Contains(point.X, point.Y);
        }

        private void ApplyPointerClip()
        {
            NativeRect rect = new NativeRect();
            rect.Left = allowedBounds.Left;
            rect.Top = allowedBounds.Top;
            rect.Right = allowedBounds.Right;
            rect.Bottom = allowedBounds.Bottom;
            ClipCursor(ref rect);
        }

        private bool TryMapPhysicalToVirtual(int physicalX, int physicalY, out int virtualX, out int virtualY)
        {
            virtualX = 0;
            virtualY = 0;
            int localX = physicalX - physicalBounds.Left;
            int localY = physicalY - physicalBounds.Top;
            if (localX < 0) localX = 0;
            if (localX >= physicalBounds.Width) localX = physicalBounds.Width - 1;
            if (localY < 0) localY = 0;
            if (localY >= physicalBounds.Height) localY = physicalBounds.Height - 1;

            if (localX < leftBounds.Width)
            {
                virtualX = leftBounds.Left + localX;
                virtualY = leftBounds.Top + localY;
                return localX < leftBounds.Width && localY < leftBounds.Height;
            }

            int rightX = localX - leftBounds.Width;
            virtualX = rightBounds.Left + rightX;
            virtualY = rightBounds.Top + localY;
            return rightX >= 0 && rightX < rightBounds.Width && localY < rightBounds.Height;
        }

        private bool TryMapVirtualToPhysical(int virtualX, int virtualY, out int physicalX, out int physicalY)
        {
            if (leftBounds.Contains(virtualX, virtualY))
            {
                physicalX = physicalBounds.Left + (virtualX - leftBounds.Left);
                physicalY = physicalBounds.Top + (virtualY - leftBounds.Top);
                return true;
            }

            if (rightBounds.Contains(virtualX, virtualY))
            {
                physicalX = physicalBounds.Left + leftBounds.Width + (virtualX - rightBounds.Left);
                physicalY = physicalBounds.Top + (virtualY - rightBounds.Top);
                return true;
            }

            physicalX = 0;
            physicalY = 0;
            return false;
        }

        private const int CursorShowing = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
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
        private struct CursorInfo
        {
            public int Size;
            public int Flags;
            public IntPtr Cursor;
            public NativePoint Position;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorInfo(ref CursorInfo info);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ClipCursor(ref NativeRect rect);

        [DllImport("user32.dll", EntryPoint = "ClipCursor", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReleaseClipCursor(IntPtr rect);

        /// <summary>
        /// Small click-through topmost window that mirrors the real system cursor
        /// on the physical display. The real cursor remains on the active virtual
        /// desktop and never loses native mouse capture or menu tracking.
        /// </summary>
        private sealed class CursorOverlayForm : Form
        {
            private readonly int iconWidth;
            private readonly int iconHeight;
            private readonly Dictionary<IntPtr, Point> hotspots = new Dictionary<IntPtr, Point>();
            private IntPtr cursorHandle;

            public CursorOverlayForm()
            {
                iconWidth = Math.Max(32, GetSystemMetrics(SystemCursorWidth));
                iconHeight = Math.Max(32, GetSystemMetrics(SystemCursorHeight));

                Text = "Dual Desktop Cursor";
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                BackColor = Color.Magenta;
                TransparencyKey = Color.Magenta;
                Size = new Size(iconWidth, iconHeight);
                AutoScaleMode = AutoScaleMode.None;
                TabStop = false;
                Cursor = Cursors.Default;
                SetStyle(
                    ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.UserPaint |
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.SupportsTransparentBackColor,
                    true);
            }

            protected override bool ShowWithoutActivation
            {
                get { return true; }
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                    cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                    cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT
                    cp.ExStyle |= 0x00080000; // WS_EX_LAYERED
                    return cp;
                }
            }

            public void UpdatePosition(Point physicalPointer)
            {
                Point hotspot;
                if (cursorHandle == IntPtr.Zero || !hotspots.TryGetValue(cursorHandle, out hotspot))
                {
                    hotspot = new Point(0, 0);
                }

                Point desired = new Point(physicalPointer.X - hotspot.X, physicalPointer.Y - hotspot.Y);
                if (Location != desired) Location = desired;
            }

            public void SetCursor(IntPtr handle, Point physicalPointer)
            {
                if (handle != cursorHandle)
                {
                    cursorHandle = handle;
                    Point hotspot;
                    if (!hotspots.TryGetValue(handle, out hotspot))
                    {
                        hotspot = ReadHotspot(handle);
                        hotspots[handle] = hotspot;
                    }
                    Invalidate();
                }
                UpdatePosition(physicalPointer);
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                SetWindowPos(
                    Handle,
                    new IntPtr(-1),
                    Left,
                    Top,
                    Width,
                    Height,
                    0x0010 | 0x0040 | 0x0200); // NOACTIVATE | SHOWWINDOW | NOOWNERZORDER
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (cursorHandle == IntPtr.Zero) return;

                IntPtr hdc = e.Graphics.GetHdc();
                try
                {
                    DrawIconEx(
                        hdc,
                        0,
                        0,
                        cursorHandle,
                        iconWidth,
                        iconHeight,
                        0,
                        IntPtr.Zero,
                        DrawIconNormal);
                }
                finally
                {
                    e.Graphics.ReleaseHdc(hdc);
                }
            }

            private static Point ReadHotspot(IntPtr cursor)
            {
                IconInfo info;
                if (GetIconInfo(cursor, out info))
                {
                    if (info.MaskBitmap != IntPtr.Zero) DeleteObject(info.MaskBitmap);
                    if (info.ColorBitmap != IntPtr.Zero) DeleteObject(info.ColorBitmap);
                    return new Point(info.HotspotX, info.HotspotY);
                }
                return new Point(0, 0);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IconInfo
        {
            [MarshalAs(UnmanagedType.Bool)]
            public bool IsIcon;
            public int HotspotX;
            public int HotspotY;
            public IntPtr MaskBitmap;
            public IntPtr ColorBitmap;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DrawIconEx(
            IntPtr hdc,
            int x,
            int y,
            IntPtr icon,
            int width,
            int height,
            int step,
            IntPtr flickerFreeBrush,
            int flags);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr handle);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        private const int SystemCursorWidth = 13;
        private const int SystemCursorHeight = 14;
        private const int DrawIconNormal = 0x0003;
    }
}
