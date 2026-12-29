using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenFit
{
    /// Moves normal windows that reach into the black strip back into the visible part.
    static class WindowRescue
    {
        static readonly HashSet<string> SkipClasses = new HashSet<string>(StringComparer.Ordinal)
        {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "NotifyIconOverflowWindow",
            "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland",
            "MultitaskingViewFrame", "ForegroundStaging", "TaskListThumbnailWnd", "#32768", "tooltips_class32",
            "Xaml_WindowedPopupClass", "SysShadow", "IME", "MSCTFIME UI", "Shell_InputSwitchTopLevelWindow",
            "EdgeUiInputTopWndClass", "ApplicationManager_ImmersiveShellWindow", "Shell_Flyout",
        };

        /// Returns how many windows were moved. Unless 'force', nothing happens while a mouse button is held
        /// (so a window being dragged is left alone).
        public static int Run(Rectangle screen, int edge, int px, bool force)
        {
            if (px <= 0) return 0;
            if (!force && (Native.GetAsyncKeyState(Native.VK_LBUTTON) & 0x8000) != 0) return 0;
            var visible = Edge.Without(screen, edge, px);
            var dead = Edge.Strip(screen, edge, px);
            int moved = 0;
            Native.EnumWindows((h, l) =>
            {
                try { if (Rescue(h, screen, visible, dead, edge)) moved++; } catch { }
                return true;
            }, IntPtr.Zero);
            return moved;
        }

        static bool Rescue(IntPtr h, Rectangle screen, Rectangle visible, Rectangle dead, int edge)
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsZoomed(h)) return false;
            int style = Native.GetWindowLong(h, Native.GWL_STYLE), ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            if ((style & Native.WS_CHILD) != 0) return false;
            if ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT)) != 0) return false;
            bool appWindow = (style & Native.WS_CAPTION) == Native.WS_CAPTION || (style & Native.WS_THICKFRAME) != 0 || (ex & Native.WS_EX_APPWINDOW) != 0;
            if (!appWindow) return false;
            int cloaked;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return false;
            if (SkipClasses.Contains(Native.ClassOf(h))) return false;

            Native.RECT wr;
            if (!Native.GetWindowRect(h, out wr)) return false;
            // the visible frame (GetWindowRect includes invisible resize borders)
            Native.RECT fr;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out fr, Marshal.SizeOf(typeof(Native.RECT))) != 0) fr = wr;
            var f = fr.ToRectangle();
            if (f.Width < 40 || f.Height < 30 || !f.IntersectsWith(dead)) return false;
            if (Screen.FromRectangle(f).Bounds != screen) return false;               // mostly on another screen
            if (f.Left <= screen.Left && f.Top <= screen.Top && f.Right >= screen.Right && f.Bottom >= screen.Bottom)
                return false;                                                         // full-screen video or game

            const int tolerance = 2;
            int dx = 0, dy = 0, dw = 0, dh = 0;
            switch (edge)
            {
                case Edge.Bottom:
                    if (f.Bottom <= visible.Bottom + tolerance) return false;
                    if (f.Height > visible.Height) { dy = visible.Top - f.Top; dh = visible.Height - f.Height; }
                    else dy = visible.Bottom - f.Bottom;
                    break;
                case Edge.Top:
                    if (f.Top >= visible.Top - tolerance) return false;
                    dy = visible.Top - f.Top;
                    if (f.Height > visible.Height) dh = visible.Height - f.Height;
                    break;
                case Edge.Right:
                    if (f.Right <= visible.Right + tolerance) return false;
                    if (f.Width > visible.Width) { dx = visible.Left - f.Left; dw = visible.Width - f.Width; }
                    else dx = visible.Right - f.Right;
                    break;
                default:
                    if (f.Left >= visible.Left - tolerance) return false;
                    dx = visible.Left - f.Left;
                    if (f.Width > visible.Width) dw = visible.Width - f.Width;
                    break;
            }
            uint flags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER;
            if (dw == 0 && dh == 0) flags |= Native.SWP_NOSIZE;
            return Native.SetWindowPos(h, IntPtr.Zero, wr.Left + dx, wr.Top + dy,
                (wr.Right - wr.Left) + dw, (wr.Bottom - wr.Top) + dh, flags);
        }
    }
}
