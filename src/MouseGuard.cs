using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace ScreenFit
{
    /// Keeps the mouse pointer out of the black strip, where you could not see it.
    /// If another screen continues beyond the strip, the pointer hops over the strip to it.
    static class MouseGuard
    {
        class Zone { public Rectangle Dead, Screen; public int Edge; }

        static volatile Zone[] zones = new Zone[0];
        static volatile Rectangle[] screens = new Rectangle[0];
        static readonly Native.HookProc Proc = HookCallback;   // must stay referenced while the hook is set
        static Thread thread;
        static int threadId;
        static int lastX, lastY;

        /// Set while the measuring overlay is open.
        public static volatile bool Paused;

        public static void Set(Rectangle dead, Rectangle screen, int edge, Rectangle[] allScreens)
        {
            screens = allScreens;
            zones = new[] { new Zone { Dead = dead, Screen = screen, Edge = edge } };
            Start();
        }

        public static void Clear() { zones = new Zone[0]; }

        static void Start()
        {
            if (thread != null) return;
            var ready = new ManualResetEvent(false);
            thread = new Thread(() =>
            {
                threadId = Native.GetCurrentThreadId();
                var hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, Proc, Native.GetModuleHandle(null), 0);
                ready.Set();
                Native.MSG msg;
                while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            });
            thread.IsBackground = true;
            thread.Name = "ScreenFit mouse guard";
            thread.Start();
            ready.WaitOne(2000);
        }

        public static void Stop()
        {
            if (thread == null) return;
            Native.PostThreadMessage(threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            thread.Join(1000);
            thread = null;
        }

        static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && wParam.ToInt32() == Native.WM_MOUSEMOVE && !Paused)
            {
                int x = Marshal.ReadInt32(lParam, 0), y = Marshal.ReadInt32(lParam, 4);
                var zs = zones;
                for (int i = 0; i < zs.Length; i++)
                {
                    if (!zs[i].Dead.Contains(x, y)) continue;
                    var p = Resolve(zs[i], x, y);
                    lastX = p.X; lastY = p.Y;
                    Native.SetCursorPos(p.X, p.Y);
                    return (IntPtr)1;      // swallow the move into the black area
                }
                lastX = x; lastY = y;
            }
            return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        static Point Resolve(Zone z, int x, int y)
        {
            bool fromVisiblePart = z.Screen.Contains(lastX, lastY) && !z.Dead.Contains(lastX, lastY);
            if (fromVisiblePart)
            {
                var beyond = Beyond(z, x, y);
                foreach (var s in screens)
                    if (s != z.Screen && s.Contains(beyond)) return beyond;   // hop to the next screen
            }
            return Inside(z, x, y);
        }

        /// Closest point of the visible part.
        static Point Inside(Zone z, int x, int y)
        {
            switch (z.Edge)
            {
                case Edge.Left: return new Point(z.Dead.Right, y);
                case Edge.Top: return new Point(x, z.Dead.Bottom);
                case Edge.Right: return new Point(z.Dead.Left - 1, y);
                default: return new Point(x, z.Dead.Top - 1);
            }
        }

        /// First point past the outer edge of the screen.
        static Point Beyond(Zone z, int x, int y)
        {
            switch (z.Edge)
            {
                case Edge.Left: return new Point(z.Screen.Left - 1, y);
                case Edge.Top: return new Point(x, z.Screen.Top - 1);
                case Edge.Right: return new Point(z.Screen.Right, y);
                default: return new Point(x, z.Screen.Bottom);
            }
        }
    }
}
