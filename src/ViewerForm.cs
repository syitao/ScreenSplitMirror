using System;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenSplitMirror
{
    /// <summary>
    /// Full-screen physical-display window. The D3D swap chain paints the two
    /// virtual desktops side by side. Mouse and keyboard input is handled
    /// natively by Windows on the virtual desktops through VirtualDesktopInput.
    /// </summary>
    internal sealed class ViewerForm : Form
    {
        private readonly Rectangle physicalBounds;

        public ViewerForm(Rectangle physicalBounds)
        {
            this.physicalBounds = physicalBounds;

            Text = "ScreenSplitMirror - Dual Desktop";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Bounds = physicalBounds;
            BackColor = Color.Black;
            ControlBox = false;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            Cursor = Cursors.Default;
            SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint, true);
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
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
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
                physicalBounds.Left,
                physicalBounds.Top,
                physicalBounds.Width,
                physicalBounds.Height,
                NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow | NativeMethods.SwpNoOwnerZOrder);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // D3D swap chain owns the surface.
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // Intentionally empty.
        }
    }
}
