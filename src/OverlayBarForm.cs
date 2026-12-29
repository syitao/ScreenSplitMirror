using System;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenSplitMirror
{
    /// <summary>
    /// A tiny always-on-top control strip hosted natively on a virtual desktop.
    /// Desktop Duplication includes it in that desktop's picture, while native
    /// pointer input can reach its buttons directly.
    /// </summary>
    internal sealed class OverlayBarForm : Form
    {
        private readonly Action stopAction;
        private readonly Action exitAction;

        public OverlayBarForm(Rectangle hostBounds, Action stopAction, Action exitAction)
        {
            this.stopAction = stopAction;
            this.exitAction = exitAction;

            bool chinese = Localization.IsChinese;
            int labelWidth = chinese ? 88 : 154;
            int stopX = 9 + labelWidth + 3;
            int exitX = stopX + 60;
            int barWidth = exitX + 56 + 8;

            Text = Localization.T("双桌面工具条", "Dual Desktop Controls");
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(barWidth, 32);
            BackColor = Color.FromArgb(26, 35, 52);
            Opacity = 0.94;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font(
                Localization.T("Microsoft YaHei UI", "Segoe UI"),
                8.5F,
                FontStyle.Regular,
                GraphicsUnit.Point);
            Location = new Point(
                hostBounds.Left + (hostBounds.Width - Width) / 2,
                hostBounds.Top + 4);

            Label label = new Label();
            label.Text = Localization.T("双桌面运行中", "Dual desktop active");
            label.ForeColor = Color.White;
            label.BackColor = Color.Transparent;
            label.Location = new Point(9, 6);
            label.Size = new Size(labelWidth, 20);

            Button stopButton = MakeButton(
                Localization.T("停止", "Stop"),
                new Point(stopX, 3),
                new Size(56, 26));
            Button exitButton = MakeButton(
                Localization.T("退出", "Exit"),
                new Point(exitX, 3),
                new Size(56, 26));
            stopButton.Click += delegate { stopAction(); };
            exitButton.Click += delegate { exitAction(); };

            Controls.Add(label);
            Controls.Add(stopButton);
            Controls.Add(exitButton);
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
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HwndTopmost,
                Left,
                Top,
                Width,
                Height,
                NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow | NativeMethods.SwpNoOwnerZOrder);
        }

        private static Button MakeButton(string text, Point location, Size size)
        {
            Button button = new Button();
            button.Text = text;
            button.Location = location;
            button.Size = size;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = Color.FromArgb(45, 62, 90);
            button.ForeColor = Color.White;
            button.TabStop = false;
            button.Cursor = Cursors.Hand;
            return button;
        }
    }
}
