using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenFit
{
    /// A black window over the damaged strip, registered with Windows as an "app bar" - the same
    /// mechanism the taskbar uses - so maximized and snapped windows stay out of that strip.
    class ReserveBar : Form
    {
        static readonly int CallbackMessage = Native.RegisterWindowMessage("ScreenFit.AppBar");
        static readonly int TaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

        Rectangle screen;
        int edge = Edge.Bottom, px;
        bool registered;

        public ReserveBar()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            Text = "ScreenFit - black area";
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public void Apply(Rectangle screen, int edge, int px)
        {
            this.screen = screen;
            this.edge = edge;
            this.px = px;
            if (!IsHandleCreated) CreateHandle();
            if (!registered) Register();
            Place();
            if (!Visible) Show();
        }

        Native.APPBARDATA Data()
        {
            var abd = new Native.APPBARDATA();
            abd.cbSize = Marshal.SizeOf(abd);
            abd.hWnd = Handle;
            return abd;
        }

        void Register()
        {
            var abd = Data();
            abd.uCallbackMessage = CallbackMessage;
            Native.SHAppBarMessage(Native.ABM_NEW, ref abd);
            registered = true;
        }

        void Unregister()
        {
            if (!registered || !IsHandleCreated) return;
            var abd = Data();
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref abd);
            registered = false;
        }

        void Place()
        {
            if (!registered) return;
            var abd = Data();
            abd.uEdge = edge;
            abd.rc = Native.RECT.From(Edge.Strip(screen, edge, px));
            Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref abd);
            // Windows pushes the strip inwards past bars already on that side (normally the taskbar).
            // They already cover part of the black area, so only reserve what is left of it.
            int taken = Math.Max(0, Inset(abd.rc.ToRectangle()));
            int need = Math.Max(0, px - taken);
            abd.rc = Native.RECT.From(Edge.Strip(Edge.Without(screen, edge, taken), edge, need));
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref abd);

            var strip = Edge.Strip(screen, edge, px);
            Native.SetWindowPos(Handle, IntPtr.Zero, strip.X, strip.Y, strip.Width, strip.Height,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        int Inset(Rectangle r)
        {
            switch (edge)
            {
                case Edge.Left: return r.Left - screen.Left;
                case Edge.Top: return r.Top - screen.Top;
                case Edge.Right: return screen.Right - r.Right;
                default: return screen.Bottom - r.Bottom;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == CallbackMessage)
            {
                if (m.WParam.ToInt32() == Native.ABN_POSCHANGED) Place();
            }
            else if (m.Msg == TaskbarCreated)
            {
                // Explorer restarted and forgot every app bar: register again
                registered = false;
                Register();
                Place();
            }
            else if (registered && m.Msg == Native.WM_ACTIVATE)
            {
                var abd = Data();
                Native.SHAppBarMessage(Native.ABM_ACTIVATE, ref abd);
            }
            else if (registered && m.Msg == Native.WM_WINDOWPOSCHANGED)
            {
                var abd = Data();
                Native.SHAppBarMessage(Native.ABM_WINDOWPOSCHANGED, ref abd);
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Unregister();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            Unregister();
            base.Dispose(disposing);
        }
    }
}
