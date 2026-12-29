using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ScreenSplitMirror
{
    /// <summary>
    /// Explorer implements the desktop icon surface as one SysListView32 that
    /// spans all extended displays. A file created through the native desktop
    /// context menu on a virtual display is therefore assigned an icon position
    /// there, not on the physical primary display. These helpers read those
    /// native item positions, let the mirror overlays avoid drawing a second
    /// copy, and move virtual-screen items onto free primary-desktop slots
    /// before dual desktop mode stops.
    /// </summary>
    internal static class DesktopListViewInterop
    {
        private const uint LvmGetItemCount = 0x1004;
        private const uint LvmSetItemPosition = 0x100F;
        private const uint LvmGetItemPosition = 0x1010;
        private const uint LvmGetItemTextW = 0x1073;

        private const uint ProcessVmOperation = 0x0008;
        private const uint ProcessVmRead = 0x0010;
        private const uint ProcessVmWrite = 0x0020;
        private const uint ProcessQueryInformation = 0x0400;
        private const uint MemCommit = 0x1000;
        private const uint MemReserve = 0x2000;
        private const uint MemRelease = 0x8000;
        private const uint PageReadWrite = 0x04;
        private const uint SmtoAbortIfHung = 0x0002;
        private const uint SendTimeoutMs = 500;

        private const int RemoteBufferSize = 4096;
        private const int TextOffset = 512;
        private const int TextCapacity = 512;

        // Measured Explorer desktop grid at the supported 1600x900 layout.
        private const int GridOriginX = 14;
        private const int GridOriginY = 2;
        private const int GridStepX = 76;
        private const int GridStepY = 103;
        private const int ItemExtentX = 70;
        private const int ItemExtentY = 96;

        private static readonly object cacheLock = new object();
        private static List<DesktopItem> cachedItems;
        private static int cachedAtTick;

        public static HashSet<string> GetDisplayNamesOnVirtualScreens()
        {
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Rectangle primary = Screen.PrimaryScreen.Bounds;
                List<DesktopItem> items = GetCachedItems();
                foreach (DesktopItem item in items)
                {
                    if (string.IsNullOrEmpty(item.Text)) continue;
                    if (!primary.Contains(item.X, item.Y)) names.Add(item.Text);
                }
            }
            catch
            {
            }
            return names;
        }

        public static int RelocateVirtualItemsToPrimary(
            Rectangle physicalBounds,
            Rectangle leftBounds,
            Rectangle rightBounds)
        {
            if (physicalBounds.Width <= 0 || physicalBounds.Height <= 0 ||
                leftBounds.Width <= 0 || rightBounds.Width <= 0)
            {
                return 0;
            }

            try
            {
                IntPtr listView = FindDesktopListView();
                if (listView == IntPtr.Zero) return 0;
                List<DesktopItem> items = ReadItems(listView);
                if (items.Count == 0) return 0;

                List<DesktopItem> movable = new List<DesktopItem>();
                List<Point> occupied = new List<Point>();
                foreach (DesktopItem item in items)
                {
                    bool onVirtual =
                        (leftBounds.Contains(item.X, item.Y) ||
                         rightBounds.Contains(item.X, item.Y)) &&
                        !physicalBounds.Contains(item.X, item.Y);
                    if (onVirtual)
                    {
                        movable.Add(item);
                    }
                    else if (physicalBounds.Contains(item.X, item.Y))
                    {
                        occupied.Add(new Point(item.X, item.Y));
                    }
                }
                if (movable.Count == 0) return 0;

                int moved = 0;
                foreach (DesktopItem item in movable)
                {
                    Point target;
                    if (!TryFindFreePrimarySlot(physicalBounds, occupied, out target)) break;
                    IntPtr result;
                    if (!SendMessage(
                            listView,
                            LvmSetItemPosition,
                            new IntPtr(item.Index),
                            new IntPtr((target.Y << 16) | (target.X & 0xFFFF)),
                            out result) ||
                        result == IntPtr.Zero)
                    {
                        continue;
                    }
                    occupied.Add(target);
                    moved++;
                }

                if (moved > 0)
                {
                    InvalidateRect(listView, IntPtr.Zero, true);
                    UpdateWindow(listView);
                }
                return moved;
            }
            catch
            {
                return 0;
            }
            finally
            {
                lock (cacheLock)
                {
                    cachedItems = null;
                }
            }
        }

        private static List<DesktopItem> GetCachedItems()
        {
            lock (cacheLock)
            {
                int now = unchecked(Environment.TickCount);
                int age = unchecked(now - cachedAtTick);
                if (cachedItems != null && age >= 0 && age < 100) return cachedItems;

                IntPtr listView = FindDesktopListView();
                cachedItems = listView == IntPtr.Zero
                    ? new List<DesktopItem>()
                    : ReadItems(listView);
                cachedAtTick = now;
                return cachedItems;
            }
        }

        private static bool TryFindFreePrimarySlot(
            Rectangle physicalBounds,
            List<Point> occupied,
            out Point target)
        {
            int workBottom = Math.Min(
                physicalBounds.Bottom,
                Screen.PrimaryScreen.WorkingArea.Bottom);
            int startX = physicalBounds.Left + GridOriginX;
            int startY = physicalBounds.Top + GridOriginY;

            for (int x = startX; x + ItemExtentX <= physicalBounds.Right; x += GridStepX)
            {
                for (int y = startY; y + ItemExtentY <= workBottom; y += GridStepY)
                {
                    bool conflict = false;
                    foreach (Point point in occupied)
                    {
                        if (Math.Abs(point.X - x) < GridStepX - 6 &&
                            Math.Abs(point.Y - y) < GridStepY - 8)
                        {
                            conflict = true;
                            break;
                        }
                    }
                    if (!conflict)
                    {
                        target = new Point(x, y);
                        return true;
                    }
                }
            }

            target = Point.Empty;
            return false;
        }

        private static List<DesktopItem> ReadItems(IntPtr listView)
        {
            List<DesktopItem> result = new List<DesktopItem>();
            uint processId;
            GetWindowThreadProcessId(listView, out processId);
            if (processId == 0) return result;

            IntPtr process = OpenProcess(
                ProcessVmOperation | ProcessVmRead | ProcessVmWrite | ProcessQueryInformation,
                false,
                processId);
            if (process == IntPtr.Zero) return result;

            IntPtr remote = VirtualAllocEx(
                process,
                IntPtr.Zero,
                (UIntPtr)RemoteBufferSize,
                MemCommit | MemReserve,
                PageReadWrite);
            if (remote == IntPtr.Zero)
            {
                CloseHandle(process);
                return result;
            }

            int itemSize = Marshal.SizeOf(typeof(LvItem));
            IntPtr local = Marshal.AllocHGlobal(itemSize);
            try
            {
                IntPtr countValue;
                if (!SendMessage(
                        listView,
                        LvmGetItemCount,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        out countValue))
                {
                    return result;
                }
                int count = countValue.ToInt32();
                if (count < 0 || count > 4096) return result;

                for (int i = 0; i < count; i++)
                {
                    IntPtr ignored;
                    if (!SendMessage(
                            listView,
                            LvmGetItemPosition,
                            new IntPtr(i),
                            remote,
                            out ignored))
                    {
                        continue;
                    }

                    byte[] pointBytes = new byte[8];
                    if (!ReadBytes(process, remote, pointBytes)) continue;
                    int x = BitConverter.ToInt32(pointBytes, 0);
                    int y = BitConverter.ToInt32(pointBytes, 4);

                    LvItem lvItem = new LvItem();
                    lvItem.iSubItem = 0;
                    lvItem.pszText = IntPtr.Add(remote, TextOffset);
                    lvItem.cchTextMax = TextCapacity;
                    Marshal.StructureToPtr(lvItem, local, false);

                    IntPtr written;
                    if (!WriteProcessMemory(
                            process,
                            remote,
                            local,
                            (UIntPtr)itemSize,
                            out written))
                    {
                        continue;
                    }

                    IntPtr charsValue;
                    if (!SendMessage(
                            listView,
                            LvmGetItemTextW,
                            new IntPtr(i),
                            remote,
                            out charsValue))
                    {
                        continue;
                    }
                    int chars = charsValue.ToInt32();
                    if (chars < 0) chars = 0;
                    if (chars > TextCapacity) chars = TextCapacity;
                    byte[] textBytes = new byte[(chars + 1) * 2];
                    if (!ReadBytes(process, IntPtr.Add(remote, TextOffset), textBytes)) continue;
                    string text = Encoding.Unicode.GetString(textBytes).TrimEnd('\0');
                    result.Add(new DesktopItem
                    {
                        Index = i,
                        X = x,
                        Y = y,
                        Text = text
                    });
                }
            }
            finally
            {
                Marshal.FreeHGlobal(local);
                VirtualFreeEx(process, remote, UIntPtr.Zero, MemRelease);
                CloseHandle(process);
            }
            return result;
        }

        private static bool ReadBytes(IntPtr process, IntPtr address, byte[] buffer)
        {
            GCHandle pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                IntPtr read;
                return ReadProcessMemory(
                    process,
                    address,
                    pin.AddrOfPinnedObject(),
                    (UIntPtr)buffer.Length,
                    out read);
            }
            finally
            {
                pin.Free();
            }
        }

        private static bool SendMessage(
            IntPtr hwnd,
            uint message,
            IntPtr wParam,
            IntPtr lParam,
            out IntPtr result)
        {
            result = IntPtr.Zero;
            IntPtr ok = SendMessageTimeout(
                hwnd,
                message,
                wParam,
                lParam,
                SmtoAbortIfHung,
                SendTimeoutMs,
                out result);
            return ok != IntPtr.Zero;
        }

        private static IntPtr FindDesktopListView()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr top, IntPtr parameter)
            {
                string className = ReadClassName(top);
                if (className != "WorkerW" && className != "Progman") return true;
                IntPtr defView = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView == IntPtr.Zero) return true;
                IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                if (listView == IntPtr.Zero || !IsWindowVisible(listView)) return true;
                found = listView;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private static string ReadClassName(IntPtr hwnd)
        {
            StringBuilder builder = new StringBuilder(128);
            GetClassName(hwnd, builder, builder.Capacity);
            return builder.ToString();
        }

        private sealed class DesktopItem
        {
            public int Index;
            public int X;
            public int Y;
            public string Text;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct LvItem
        {
            public uint mask;
            public int iItem;
            public int iSubItem;
            public uint state;
            public uint stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
            public int iIndent;
            public int iGroupId;
            public uint cColumns;
            public IntPtr puColumns;
            public IntPtr piColFmt;
            public int iGroup;
        }

        private delegate bool EnumWindowsDelegate(IntPtr hwnd, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsDelegate callback, IntPtr parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(
            IntPtr parent,
            IntPtr childAfter,
            string className,
            string windowTitle);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(
            IntPtr hwnd,
            StringBuilder className,
            int capacity);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hwnd,
            uint message,
            IntPtr wParam,
            IntPtr lParam,
            uint flags,
            uint timeout,
            out IntPtr result);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateWindow(IntPtr hwnd);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAllocEx(
            IntPtr process,
            IntPtr address,
            UIntPtr size,
            uint allocationType,
            uint protect);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool VirtualFreeEx(
            IntPtr process,
            IntPtr address,
            UIntPtr size,
            uint freeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WriteProcessMemory(
            IntPtr process,
            IntPtr address,
            IntPtr buffer,
            UIntPtr size,
            out IntPtr written);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReadProcessMemory(
            IntPtr process,
            IntPtr address,
            IntPtr buffer,
            UIntPtr size,
            out IntPtr read);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
