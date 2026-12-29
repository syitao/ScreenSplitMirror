using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ScreenSplitMirror
{
    /// <summary>
    /// Windows Explorer draws desktop icons only on the primary monitor. This
    /// transparent, bottom-most window lives on one virtual desktop and mirrors
    /// the user's and public desktop items there. Double-click invokes the real
    /// shortcut/file with ShellExecute, so the resulting app is placed in the
    /// same virtual pane by DesktopWindowPlacement.
    /// </summary>
    internal sealed class DesktopIconOverlayForm : Form
    {
        private readonly Rectangle hostBounds;
        private readonly Timer refreshTimer;
        private readonly Timer shellTimer;
        private readonly Font labelFont;
        private readonly StringFormat labelFormat;
        private readonly List<IconEntry> items = new List<IconEntry>();
        private readonly int columns;
        private string signature = "";
        private int selectedIndex = -1;
        private int hoverIndex = -1;
        private IntPtr taskbarHandle;
        private bool raisedForShowDesktop;

        private const int CellWidth = 94;
        private const int CellHeight = 92;
        private const int IconSize = 48;
        private const int IconTop = 4;
        private const int LabelTop = 55;
        private const int GridTop = 46;
        private const int SideMargin = 8;

        public DesktopIconOverlayForm(Rectangle hostBounds, string sideName)
        {
            this.hostBounds = hostBounds;
            columns = Math.Max(1, (hostBounds.Width - SideMargin * 2) / CellWidth);

            Text = "Dual Desktop Icons - " + sideName;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = hostBounds;
            BackColor = Color.Black;
            TransparencyKey = Color.Black;
            AutoScaleMode = AutoScaleMode.None;
            TabStop = false;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor,
                true);

            labelFont = new Font(
                Localization.T("Microsoft YaHei UI", "Segoe UI"),
                9F,
                FontStyle.Regular,
                GraphicsUnit.Point);
            labelFormat = new StringFormat();
            labelFormat.Alignment = StringAlignment.Center;
            labelFormat.LineAlignment = StringAlignment.Near;
            labelFormat.Trimming = StringTrimming.EllipsisCharacter;

            reloadItems(true);
            refreshTimer = new Timer();
            refreshTimer.Interval = 450;
            refreshTimer.Tick += RefreshTimer_Tick;
            refreshTimer.Start();
            shellTimer = new Timer();
            shellTimer.Interval = 80;
            shellTimer.Tick += ShellTimer_Tick;
            shellTimer.Start();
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
                cp.ExStyle |= 0x00080000; // WS_EX_LAYERED (TransparencyKey)
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // HWND_BOTTOM keeps icons behind real application windows on the
            // virtual display while remaining above the Explorer wallpaper.
            SetWindowPos(
                Handle,
                new IntPtr(1),
                hostBounds.Left,
                hostBounds.Top,
                hostBounds.Width,
                hostBounds.Height,
                0x0010 | 0x0040 | 0x0200); // NOACTIVATE | SHOWWINDOW | NOOWNERZORDER
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            int gridWidth = columns * CellWidth;
            int originX = Math.Max(0, (ClientSize.Width - gridWidth) / 2);
            using (SolidBrush textBrush = new SolidBrush(Color.White))
            using (SolidBrush outlineBrush = new SolidBrush(Color.FromArgb(10, 20, 34)))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    Rectangle cell = CellRectangle(i, originX);
                    if (i == selectedIndex)
                    {
                        using (SolidBrush selection = new SolidBrush(Color.FromArgb(38, 92, 158)))
                        using (Pen border = new Pen(Color.FromArgb(120, 180, 245)))
                        {
                            RectangleF selectionRect = new RectangleF(
                                cell.X + 1,
                                cell.Y + 1,
                                cell.Width - 2,
                                cell.Height - 2);
                            g.FillRectangle(selection, selectionRect);
                            g.DrawRectangle(border, selectionRect.X, selectionRect.Y, selectionRect.Width, selectionRect.Height);
                        }
                    }
                    else if (i == hoverIndex)
                    {
                        using (SolidBrush hover = new SolidBrush(Color.FromArgb(12, 25, 42)))
                        {
                            g.FillRectangle(hover, cell.X + 1, cell.Y + 1, cell.Width - 2, cell.Height - 2);
                        }
                    }

                    int iconX = cell.X + (cell.Width - IconSize) / 2;
                    int iconY = cell.Y + IconTop;
                    IconEntry item = items[i];
                    if (item.Icon != null)
                    {
                        g.DrawIcon(item.Icon, new Rectangle(iconX, iconY, IconSize, IconSize));
                    }

                    Rectangle labelRect = new Rectangle(
                        cell.X + 2,
                        cell.Y + LabelTop,
                        cell.Width - 4,
                        CellHeight - LabelTop - 2);
                    string label = item.Name;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            Rectangle shadowRect = labelRect;
                            shadowRect.Offset(dx, dy);
                            g.DrawString(label, labelFont, outlineBrush, shadowRect, labelFormat);
                        }
                    }
                    g.DrawString(label, labelFont, textBrush, labelRect, labelFormat);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = HitTest(e.Location);
            if (hit != hoverIndex)
            {
                hoverIndex = hit;
                Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverIndex != -1)
            {
                hoverIndex = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int hit = HitTest(e.Location);
            if (hit != selectedIndex)
            {
                selectedIndex = hit;
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int hit = HitTest(e.Location);
            if (hit < 0) return;
            selectedIndex = hit;
            Invalidate();
            OpenItem(items[hit]);
        }

        private void OpenItem(IconEntry item)
        {
            try
            {
                ProcessStartInfo start = new ProcessStartInfo(item.Path);
                start.UseShellExecute = true;
                string directory = Path.GetDirectoryName(item.Path);
                if (!string.IsNullOrEmpty(directory)) start.WorkingDirectory = directory;
                Process.Start(start);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    Localization.T("无法打开桌面项目：", "Unable to open desktop item: ") + ex.Message,
                    Localization.ControlWindowTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private Rectangle CellRectangle(int index, int originX)
        {
            int column = index % columns;
            int row = index / columns;
            return new Rectangle(
                originX + column * CellWidth,
                GridTop + row * CellHeight,
                CellWidth,
                CellHeight);
        }

        private int HitTest(Point point)
        {
            int gridWidth = columns * CellWidth;
            int originX = Math.Max(0, (ClientSize.Width - gridWidth) / 2);
            for (int i = 0; i < items.Count; i++)
            {
                if (CellRectangle(i, originX).Contains(point)) return i;
            }
            return -1;
        }

        private void RefreshTimer_Tick(object sender, EventArgs e)
        {
            reloadItems(false);
        }

        /// <summary>
        /// Windows "Show desktop" raises its WorkerW above normal applications,
        /// which also covers bottom-most icon windows and secondary taskbars.
        /// While the shell desktop is foreground, re-seat the native taskbar
        /// above WorkerW and keep this icon layer directly below that taskbar.
        /// Topmost ScreenSplitMirror controls remain above both. When an app is
        /// activated again, return the icon layer to the bottom of normal Z-order.
        /// </summary>
        private void ShellTimer_Tick(object sender, EventArgs e)
        {
            bool shellDesktopActive = IsShellDesktopForeground();
            if (shellDesktopActive)
            {
                if (taskbarHandle == IntPtr.Zero || !IsWindow(taskbarHandle))
                {
                    taskbarHandle = FindSecondaryTaskbar();
                }
                if (taskbarHandle != IntPtr.Zero)
                {
                    SetWindowPos(
                        taskbarHandle,
                        IntPtr.Zero, // HWND_TOP, but still below topmost controls
                        0,
                        0,
                        0,
                        0,
                        SwpNoMove | SwpNoSize | SwpNoActivate);
                    SetWindowPos(
                        Handle,
                        taskbarHandle,
                        0,
                        0,
                        0,
                        0,
                        SwpNoMove | SwpNoSize | SwpNoActivate);
                    raisedForShowDesktop = true;
                }
            }
            else if (raisedForShowDesktop)
            {
                SetWindowPos(
                    Handle,
                    new IntPtr(1), // HWND_BOTTOM
                    0,
                    0,
                    0,
                    0,
                    SwpNoMove | SwpNoSize | SwpNoActivate);
                raisedForShowDesktop = false;
            }
        }

        private static bool IsShellDesktopForeground()
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;
            string className = ReadClassName(foreground);
            return className == "WorkerW" || className == "Progman";
        }

        private IntPtr FindSecondaryTaskbar()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hwnd, IntPtr parameter)
            {
                if (!IsWindowVisible(hwnd)) return true;
                if (ReadClassName(hwnd) != "Shell_SecondaryTrayWnd") return true;
                NativeRect rect;
                if (!GetWindowRect(hwnd, out rect)) return true;
                if (rect.Left == hostBounds.Left &&
                    rect.Top == hostBounds.Bottom - 40 &&
                    rect.Right == hostBounds.Right)
                {
                    found = hwnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static string ReadClassName(IntPtr hwnd)
        {
            StringBuilder builder = new StringBuilder(128);
            GetClassName(hwnd, builder, builder.Capacity);
            return builder.ToString();
        }

        private void reloadItems(bool force)
        {
            List<string> paths = new List<string>();
            StringBuilder newSignature = new StringBuilder();
            HashSet<string> uniqueDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> nativeVirtualNames = DesktopListViewInterop.GetDisplayNamesOnVirtualScreens();
            string[] nativeNames = new string[nativeVirtualNames.Count];
            nativeVirtualNames.CopyTo(nativeNames);
            Array.Sort(nativeNames, StringComparer.OrdinalIgnoreCase);
            newSignature.Append("native-virtual:");
            foreach (string nativeName in nativeNames)
            {
                newSignature.Append(nativeName).Append(';');
            }
            newSignature.Append('|');
            string[] directories =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            };

            foreach (string directory in directories)
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory) ||
                    !uniqueDirectories.Add(directory))
                {
                    continue;
                }

                string[] entries;
                try { entries = Directory.GetFileSystemEntries(directory); }
                catch { continue; }
                Array.Sort(entries, StringComparer.CurrentCultureIgnoreCase);
                newSignature.Append(directory).Append('|');
                foreach (string path in entries)
                {
                    try
                    {
                        FileAttributes attributes = File.GetAttributes(path);
                        if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        string fileName = Path.GetFileName(path);
                        if (fileName.StartsWith("~$", StringComparison.Ordinal)) continue;
                        newSignature.Append(fileName).Append('@').Append(File.GetLastWriteTimeUtc(path).Ticks).Append(';');
                        string extension = Path.GetExtension(path);
                        string displayName =
                            extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
                            extension.Equals(".url", StringComparison.OrdinalIgnoreCase)
                                ? Path.GetFileNameWithoutExtension(path)
                                : fileName;
                        if (nativeVirtualNames.Contains(fileName) ||
                            nativeVirtualNames.Contains(displayName))
                        {
                            // Explorer is already drawing this newly created item
                            // natively on the originating virtual monitor. Do not
                            // add a second mirrored copy on either icon layer.
                            continue;
                        }
                        paths.Add(path);
                    }
                    catch
                    {
                    }
                }
            }

            string newValue = newSignature.ToString();
            if (!force && newValue == signature) return;
            signature = newValue;

            List<IconEntry> loaded = new List<IconEntry>();
            foreach (string path in paths)
            {
                string extension = Path.GetExtension(path);
                string name = extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
                              extension.Equals(".url", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(path)
                    : Path.GetFileName(path);
                loaded.Add(new IconEntry { Name = name, Path = path, Icon = ExtractIcon(path) });
            }
            loaded.Sort(delegate(IconEntry a, IconEntry b)
            {
                return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });

            foreach (IconEntry old in items)
            {
                if (old.Icon != null) old.Icon.Dispose();
            }
            items.Clear();
            items.AddRange(loaded);
            selectedIndex = -1;
            hoverIndex = -1;
            if (IsHandleCreated) Invalidate();
        }

        private static Icon ExtractIcon(string path)
        {
            ShellFileInfo info = new ShellFileInfo();
            IntPtr result = SHGetFileInfo(
                path,
                0,
                ref info,
                (uint)Marshal.SizeOf(typeof(ShellFileInfo)),
                ShellIcon | ShellLargeIcon);
            if (result != IntPtr.Zero && info.IconHandle != IntPtr.Zero)
            {
                try
                {
                    using (Icon borrowed = Icon.FromHandle(info.IconHandle))
                    {
                        return (Icon)borrowed.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(info.IconHandle);
                }
            }

            try
            {
                Icon associated = Icon.ExtractAssociatedIcon(path);
                if (associated != null) return associated;
            }
            catch
            {
            }
            return (Icon)SystemIcons.Application.Clone();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                refreshTimer.Stop();
                refreshTimer.Dispose();
                shellTimer.Stop();
                shellTimer.Dispose();
                foreach (IconEntry item in items)
                {
                    if (item.Icon != null) item.Icon.Dispose();
                }
                items.Clear();
                labelFormat.Dispose();
                labelFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class IconEntry
        {
            public string Name;
            public string Path;
            public Icon Icon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private delegate bool EnumWindowsDelegate(IntPtr hwnd, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsDelegate callback, IntPtr parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int capacity);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoActivate = 0x0010;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellFileInfo
        {
            public IntPtr IconHandle;
            public int IconIndex;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string TypeName;
        }

        private const uint ShellLargeIcon = 0x000000000;
        private const uint ShellIcon = 0x000000100;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(
            string path,
            uint fileAttributes,
            ref ShellFileInfo info,
            uint infoSize,
            uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr icon);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);
    }
}
