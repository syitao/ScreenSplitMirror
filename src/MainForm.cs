using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSplitMirror
{
    internal sealed class MainForm : Form
    {
        private readonly Label titleLabel;
        private readonly Label subtitleLabel;
        private readonly Label statusLabel;
        private readonly Label detailLabel;
        private readonly Label hintLabel;
        private readonly Button toggleButton;
        private readonly Button displaySettingsButton;
        private readonly Button exitButton;
        private readonly System.Windows.Forms.Timer statusTimer;
        private readonly string statusFilePath;

        private DualDesktopEngine engine;
        private ViewerForm viewer;
        private DesktopIconOverlayForm leftIcons;
        private DesktopIconOverlayForm rightIcons;
        private OverlayBarForm overlay;
        private OverlayBarForm rightOverlay;
        private VirtualDesktopInput desktopInput;
        private Rectangle activePhysicalBounds;
        private Rectangle activeLeftBounds;
        private Rectangle activeRightBounds;
        private string activePrimaryName;
        private string activeVirtualNames;
        private bool closing;

        public MainForm()
        {
            Text = Localization.ControlWindowTitle;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(245, 247, 250);
            ForeColor = Color.FromArgb(32, 38, 48);
            ClientSize = new Size(560, 300);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;

            titleLabel = new Label();
            titleLabel.Text = Localization.T("双桌面分屏", "Dual Desktop");
            titleLabel.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold, GraphicsUnit.Point);
            titleLabel.ForeColor = Color.FromArgb(24, 58, 110);
            titleLabel.Location = new Point(24, 18);
            titleLabel.Size = new Size(510, 34);

            subtitleLabel = new Label();
            subtitleLabel.Text = Localization.T(
                "同一块物理屏并排显示两个独立 Windows 桌面（GPU 实时 + 原生输入）",
                "Two independent Windows desktops side by side on one physical display");
            subtitleLabel.ForeColor = Color.FromArgb(90, 99, 112);
            subtitleLabel.Location = new Point(26, 54);
            subtitleLabel.Size = new Size(510, 22);

            statusLabel = new Label();
            statusLabel.Text = Localization.T("准备中…", "Preparing…");
            statusLabel.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point);
            statusLabel.BackColor = Color.White;
            statusLabel.ForeColor = Color.FromArgb(60, 68, 82);
            statusLabel.BorderStyle = BorderStyle.FixedSingle;
            statusLabel.Location = new Point(26, 88);
            statusLabel.Size = new Size(508, 44);
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusLabel.Padding = new Padding(10, 0, 8, 0);

            detailLabel = new Label();
            detailLabel.Text = Localization.T(
                "等待检测物理屏与两块独立虚拟桌面…",
                "Waiting for the physical display and two virtual desktops…");
            detailLabel.ForeColor = Color.FromArgb(90, 99, 112);
            detailLabel.Location = new Point(28, 142);
            detailLabel.Size = new Size(506, 42);

            hintLabel = new Label();
            hintLabel.Text = Localization.T(
                "左右桌面顶部各有“停止 / 退出”工具条；鼠标移动、右键子菜单、拖动与键盘均为对应桌面的原生输入。",
                "Each desktop has Stop / Exit controls. Mouse, submenus, drag, wheel and keyboard stay on the selected desktop.");
            hintLabel.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            hintLabel.ForeColor = Color.FromArgb(120, 128, 140);
            hintLabel.Location = new Point(28, 248);
            hintLabel.Size = new Size(506, 42);

            toggleButton = MakeButton(
                Localization.T("停止双桌面", "Stop Dual Desktop"),
                new Point(26, 200),
                new Size(184, 38));
            displaySettingsButton = MakeButton(
                Localization.T("显示设置", "Display Settings"),
                new Point(220, 200),
                new Size(144, 38));
            exitButton = MakeButton(
                Localization.T("退出", "Exit"),
                new Point(374, 200),
                new Size(160, 38));
            toggleButton.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point);
            toggleButton.BackColor = Color.FromArgb(39, 94, 171);
            toggleButton.ForeColor = Color.White;
            toggleButton.FlatAppearance.BorderColor = Color.FromArgb(39, 94, 171);
            toggleButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(31, 78, 146);

            toggleButton.Click += ToggleButton_Click;
            displaySettingsButton.Click += DisplaySettingsButton_Click;
            exitButton.Click += ExitButton_Click;

            Controls.Add(titleLabel);
            Controls.Add(subtitleLabel);
            Controls.Add(statusLabel);
            Controls.Add(detailLabel);
            Controls.Add(toggleButton);
            Controls.Add(displaySettingsButton);
            Controls.Add(exitButton);
            Controls.Add(hintLabel);

            statusTimer = new System.Windows.Forms.Timer();
            statusTimer.Interval = 500;
            statusTimer.Tick += StatusTimer_Tick;

            statusFilePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ScreenSplitMirror",
                "status.txt");

            Shown += MainForm_Shown;
            FormClosing += MainForm_FormClosing;
        }

        private static Button MakeButton(string text, Point location, Size size)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = location;
            b.Size = size;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(32, 38, 48);
            b.FlatAppearance.BorderColor = Color.FromArgb(196, 203, 213);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(235, 240, 247);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private void MainForm_Shown(object sender, EventArgs e)
        {
            statusTimer.Start();
            BeginInvoke(new MethodInvoker(StartDualDesktop));
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            closing = true;
            statusTimer.Stop();
            StopDualDesktop(false);
        }

        private void ToggleButton_Click(object sender, EventArgs e)
        {
            if (engine != null || viewer != null || overlay != null || rightOverlay != null || desktopInput != null)
                StopDualDesktop(true);
            else
                StartDualDesktop();
        }

        private void DisplaySettingsButton_Click(object sender, EventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SetStatus(
                    Localization.T("无法打开显示设置：", "Unable to open Display Settings: ") + ex.Message,
                    true,
                    false);
            }
        }

        private void ExitButton_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void StartDualDesktop()
        {
            if (closing || engine != null) return;

            try
            {
                CloseDesktopWindows();
                Screen physical = Screen.PrimaryScreen;
                Screen left;
                Screen right;

                if (!FindVirtualDesktopPair(physical, out left, out right))
                {
                    SetStatus(
                        Localization.T(
                            "正在等待两块独立虚拟桌面就绪…",
                            "Waiting for both virtual desktops to become ready…"),
                        false,
                        false);
                    TryEnableExtendedDesktop();
                    Thread.Sleep(1800);
                    physical = Screen.PrimaryScreen;
                    FindVirtualDesktopPair(physical, out left, out right);
                }

                if (left == null || right == null)
                {
                    throw new InvalidOperationException(Localization.T(
                        "未检测到两块可并排显示的独立虚拟桌面。\r\n\r\n" +
                        "需要两块高度与物理屏一致、宽度之和等于物理屏宽度的虚拟显示器。\r\n" +
                        "请确认 Virtual Display Driver 的两块 800×900 虚拟屏已处于“扩展”状态。",
                        "Two virtual desktops suitable for side-by-side display were not detected.\r\n\r\n" +
                        "Two virtual displays with the same height as the physical display and widths that add up to its width are required.\r\n" +
                        "Make sure both 800×900 Virtual Display Driver displays are active in Extended mode."));
                }

                activePhysicalBounds = physical.Bounds;
                activeLeftBounds = left.Bounds;
                activeRightBounds = right.Bounds;
                activePrimaryName = physical.DeviceName;
                activeVirtualNames = left.DeviceName + " / " + right.DeviceName;

                viewer = new ViewerForm(activePhysicalBounds);
                viewer.Show();
                Application.DoEvents();

                engine = new DualDesktopEngine(
                    viewer.Handle,
                    left.DeviceName,
                    right.DeviceName,
                    activePhysicalBounds.Width,
                    activePhysicalBounds.Height,
                    activeLeftBounds.Width,
                    activeRightBounds.Width);
                engine.Start();

                leftIcons = new DesktopIconOverlayForm(activeLeftBounds, "Left");
                leftIcons.Show();
                rightIcons = new DesktopIconOverlayForm(activeRightBounds, "Right");
                rightIcons.Show();
                Application.DoEvents();

                // Host one native control strip on each virtual desktop. The
                // duplication engine captures them into the composite and the
                // real pointer can click them without leaving the virtual screens.
                overlay = new OverlayBarForm(activeLeftBounds, StopFromOverlay, ExitFromOverlay);
                overlay.Show();
                rightOverlay = new OverlayBarForm(activeRightBounds, StopFromOverlay, ExitFromOverlay);
                rightOverlay.Show();
                Application.DoEvents();

                desktopInput = new VirtualDesktopInput(
                    activePhysicalBounds,
                    activeLeftBounds,
                    activeRightBounds);
                desktopInput.Start();

                toggleButton.Text = Localization.T("停止双桌面", "Stop Dual Desktop");
                SetStatus(
                    Localization.Format(
                        "● 双桌面运行中：{0}（左） + {1}（右）",
                        "● Dual desktop active: {0} (left) + {1} (right)",
                        left.DeviceName, right.DeviceName),
                    false,
                    true);
                detailLabel.Text = Localization.Format(
                    "{0}×{1} 物理屏  =  左桌面 {2}×{3}   +   右桌面 {4}×{5}",
                    "{0}×{1} physical  =  left {2}×{3}  +  right {4}×{5}",
                    activePhysicalBounds.Width, activePhysicalBounds.Height,
                    activeLeftBounds.Width, activeLeftBounds.Height,
                    activeRightBounds.Width, activeRightBounds.Height);
                WriteStatus("starting");
                Hide();
            }
            catch (Exception ex)
            {
                if (desktopInput != null)
                {
                    try { desktopInput.Dispose(); } catch { }
                    desktopInput = null;
                }
                if (engine != null)
                {
                    try { engine.Dispose(); } catch { }
                    engine = null;
                }
                CloseDesktopWindows();
                if (!Visible) Show();
                ShowStartError(ex.Message);
            }
        }

        private static bool FindVirtualDesktopPair(Screen physical, out Screen left, out Screen right)
        {
            left = null;
            right = null;
            List<Screen> candidates = Screen.AllScreens
                .Where(s => !s.Primary && s.Bounds.Height == physical.Bounds.Height && s.Bounds.Width > 0)
                .OrderBy(s => s.Bounds.X)
                .ThenBy(s => s.Bounds.Y)
                .ToList();

            for (int i = 0; i < candidates.Count; i++)
            {
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    if (candidates[i].Bounds.Width + candidates[j].Bounds.Width == physical.Bounds.Width)
                    {
                        left = candidates[i];
                        right = candidates[j];
                        return true;
                    }
                }
            }
            return false;
        }

        private static void TryEnableExtendedDesktop()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("DisplaySwitch.exe", "/extend");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch
            {
            }
        }

        private void StopFromOverlay()
        {
            StopDualDesktop(true);
        }

        private void ExitFromOverlay()
        {
            closing = true;
            statusTimer.Stop();
            StopDualDesktop(false);
            Close();
        }

        private void StopDualDesktop(bool showControl)
        {
            if (desktopInput != null)
            {
                try { desktopInput.Dispose(); } catch { }
                desktopInput = null;
            }
            if (engine != null)
            {
                try { engine.Stop(); } catch { }
                try { engine.Dispose(); } catch { }
                engine = null;
            }
            CloseDesktopWindows();
            DesktopListViewInterop.RelocateVirtualItemsToPrimary(
                activePhysicalBounds,
                activeLeftBounds,
                activeRightBounds);

            if (showControl && !closing && !IsDisposed)
            {
                Show();
                WindowState = FormWindowState.Normal;
                BringToFront();
                Activate();
                toggleButton.Text = Localization.T("启动双桌面", "Start Dual Desktop");
                SetStatus(Localization.T("双桌面已停止。", "Dual desktop stopped."), false, false);
                detailLabel.Text = Localization.T(
                    "点击“启动双桌面”可在物理屏上重新并排显示两个独立桌面。",
                    "Click Start Dual Desktop to show both desktops side by side again.");
                WriteStatus("stopped");
            }
            else
            {
                // Exiting from the overlay or closing the hidden control window must
                // not leave a stale "running" status behind.
                WriteStatus("stopped");
            }
        }

        private void CloseDesktopWindows()
        {
            if (leftIcons != null)
            {
                try { leftIcons.Close(); leftIcons.Dispose(); } catch { }
                leftIcons = null;
            }
            if (rightIcons != null)
            {
                try { rightIcons.Close(); rightIcons.Dispose(); } catch { }
                rightIcons = null;
            }
            if (overlay != null)
            {
                try { overlay.Close(); overlay.Dispose(); } catch { }
                overlay = null;
            }
            if (rightOverlay != null)
            {
                try { rightOverlay.Close(); rightOverlay.Dispose(); } catch { }
                rightOverlay = null;
            }
            if (viewer != null)
            {
                try { viewer.Close(); viewer.Dispose(); } catch { }
                viewer = null;
            }
        }

        private void StatusTimer_Tick(object sender, EventArgs e)
        {
            if (engine == null) return;
            string error = engine.LastError;
            if (!string.IsNullOrEmpty(error))
            {
                StopDualDesktop(true);
                ShowRuntimeError(error);
                return;
            }

            if (engine.IsRunning)
            {
                string gpu = engine.GpuName;
                double fps = engine.CurrentFps;
                long frames = engine.TotalFrames;
                string[] names = activeVirtualNames.Split(new[] { " / " }, StringSplitOptions.None);
                string leftName = names.Length > 0 ? names[0] : "";
                string rightName = names.Length > 1 ? names[1] : "";
                SetStatus(
                    Localization.Format(
                        "● 双桌面运行中：{0}（左） + {1}（右）",
                        "● Dual desktop active: {0} (left) + {1} (right)",
                        leftName, rightName),
                    false,
                    true);
                detailLabel.Text =
                    Localization.T("GPU：", "GPU: ") + (string.IsNullOrEmpty(gpu) ? "Direct3D 11" : gpu) +
                    Localization.T("   |   刷新率：", "   |   Frame rate: ") + fps.ToString("0.0") + " FPS" +
                    Localization.T("   |   累计帧：", "   |   Frames: ") + frames +
                    Localization.T("\r\n物理屏：", "\r\nPhysical display: ") + activePrimaryName +
                    Localization.T("   虚拟桌面：", "   Virtual desktops: ") + activeVirtualNames;
                WriteStatus("running", null, fps, frames);
            }
        }

        private void ShowStartError(string message)
        {
            toggleButton.Text = Localization.T("重试启动", "Retry");
            SetStatus(
                Localization.T("双桌面未运行：", "Dual desktop is not running: ") + FirstLine(message),
                true,
                false);
            detailLabel.Text = Localization.T(
                "需要两块高度与物理屏一致、宽度之和等于物理屏宽度的虚拟显示器。",
                "Two virtual displays matching the physical height and together matching its width are required.");
            WriteStatus("error", message);
            if (!closing && Visible)
            {
                MessageBox.Show(this, message, Localization.ControlWindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ShowRuntimeError(string message)
        {
            toggleButton.Text = Localization.T("启动双桌面", "Start Dual Desktop");
            SetStatus(
                Localization.T("双桌面已停止：", "Dual desktop stopped: ") + FirstLine(message),
                true,
                false);
            detailLabel.Text = Localization.T(
                "显示配置可能已变化。确认两块虚拟屏仍处于扩展状态后，点击“启动双桌面”重试。",
                "The display configuration may have changed. Confirm both virtual displays are still extended, then click Start Dual Desktop.");
            WriteStatus("error", message);
            if (!closing && Visible)
            {
                MessageBox.Show(this, message, Localization.ControlWindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static string FirstLine(string message)
        {
            if (string.IsNullOrEmpty(message)) return Localization.T("未知错误", "Unknown error");
            int index = message.IndexOf('\n');
            return index >= 0 ? message.Substring(0, index).Trim() : message.Trim();
        }

        private void SetStatus(string text, bool error, bool active)
        {
            if (IsDisposed) return;
            statusLabel.Text = text;
            if (error)
            {
                statusLabel.BackColor = Color.FromArgb(253, 235, 235);
                statusLabel.ForeColor = Color.FromArgb(176, 32, 32);
            }
            else if (active)
            {
                statusLabel.BackColor = Color.FromArgb(232, 245, 233);
                statusLabel.ForeColor = Color.FromArgb(27, 94, 32);
            }
            else
            {
                statusLabel.BackColor = Color.White;
                statusLabel.ForeColor = Color.FromArgb(60, 68, 82);
            }
        }

        private void WriteStatus(string state, string errorMessage = null, double fps = 0.0, long frames = 0)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(statusFilePath));
                string text =
                    "mode=dual-desktop\r\n" +
                    "state=" + state + "\r\n" +
                    "physical=" + activePrimaryName + "\r\n" +
                    "physicalBounds=" + activePhysicalBounds.Width + "x" + activePhysicalBounds.Height +
                    "@" + activePhysicalBounds.X + "," + activePhysicalBounds.Y + "\r\n" +
                    "leftDesktop=" + activeLeftBounds.Width + "x" + activeLeftBounds.Height +
                    "@" + activeLeftBounds.X + "," + activeLeftBounds.Y + "\r\n" +
                    "rightDesktop=" + activeRightBounds.Width + "x" + activeRightBounds.Height +
                    "@" + activeRightBounds.X + "," + activeRightBounds.Y + "\r\n" +
                    "virtualScreens=" + activeVirtualNames + "\r\n" +
                    "gpu=" + (engine != null ? engine.GpuName : "") + "\r\n" +
                    "fps=" + fps.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "\r\n" +
                    "frames=" + frames + "\r\n" +
                    "placement=" + (desktopInput != null ? desktopInput.DescribePlacement() : "") + "\r\n" +
                    "error=" + (errorMessage ?? "") + "\r\n";
                File.WriteAllText(statusFilePath, text);
            }
            catch
            {
            }
        }
    }
}
