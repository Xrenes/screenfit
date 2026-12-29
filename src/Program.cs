using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("ScreenFit")]
[assembly: AssemblyDescription("Keeps windows, the mouse pointer and the taskbar out of a damaged part of the screen")]
[assembly: AssemblyProduct("ScreenFit")]
[assembly: AssemblyCompany("ScreenFit")]
[assembly: AssemblyCopyright("Personal use")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace ScreenFit
{
    static class Program
    {
        public const string MutexName = "Local\\ScreenFit.Instance";
        public const string ShowEventName = "Local\\ScreenFit.Show";
        public const string QuitEventName = "Local\\ScreenFit.Quit";

        /// ScreenFit.exe               open ScreenFit (installs itself for this user on first run)
        /// ScreenFit.exe /background   start in the tray (used by "start with Windows")
        /// ScreenFit.exe /uninstall    remove it again (Settings > Apps uses this)
        /// ScreenFit.exe /portable     run from where it is, without installing
        /// ScreenFit.exe /diag         write what ScreenFit detects to %TEMP%\ScreenFit\diag.txt
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool background = Has(args, "/background");

            if (Has(args, "/diag")) { WriteDiagnostics(); return 0; }
            if (Has(args, "/uninstall")) { Installer.Uninstall(Has(args, "/quiet")); return 0; }

            var mutex = new Mutex(false, MutexName);
            if (!Acquire(mutex, 0))
            {
                bool newerBuild = !Installer.RunningInstalledCopy && File.Exists(Installer.Exe) && !Installer.SameAsInstalled();
                if (!newerBuild) { Signal(ShowEventName); return 0; }      // already running: just show it
                Signal(QuitEventName);                                      // an older version is running: replace it
                if (!Acquire(mutex, 15000))
                {
                    MessageBox.Show("ScreenFit is already running and could not be closed.", "ScreenFit");
                    return 1;
                }
            }

            if (!Installer.RunningInstalledCopy && !Has(args, "/portable"))
            {
                try
                {
                    Installer.Install();
                    mutex.ReleaseMutex();
                    Process.Start(new ProcessStartInfo(Installer.Exe, background ? "/background" : "") { UseShellExecute = false });
                    return 0;
                }
                catch { /* could not install: run from here instead */ }
            }

            var context = new ApplicationContext();
            using (new MainForm(context, background))
                Application.Run(context);
            try { mutex.ReleaseMutex(); } catch { }
            GC.KeepAlive(mutex);
            return 0;
        }

        static bool Acquire(Mutex m, int ms)
        {
            try { return m.WaitOne(ms); }
            catch (AbandonedMutexException) { return true; }
        }

        public static void Signal(string name)
        {
            try { using (var e = EventWaitHandle.OpenExisting(name)) e.Set(); }
            catch { }
        }

        static bool Has(string[] args, string flag)
        {
            return args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
        }

        static void WriteDiagnostics()
        {
            var sb = new StringBuilder();
            sb.AppendLine("ScreenFit " + Installer.Version + " diagnostics, " + DateTime.Now);
            sb.AppendLine("Windows build " + Taskbar.WindowsBuild + (Taskbar.IsWindows11 ? " (Windows 11)" : " (Windows 10)"));
            sb.AppendLine("ExplorerPatcher installed: " + Taskbar.ExplorerPatcherInstalled + ", style " + Taskbar.ExplorerPatcherStyle +
                          ", Windows 11 taskbar running: " + Taskbar.Windows11TaskbarRunning + ", taskbar can move: " + Taskbar.CanMove);
            sb.AppendLine("Installed copy: " + Installer.Exe + " (exists: " + File.Exists(Installer.Exe) + "), start with Windows: " + Installer.Autostart);
            var monitors = Monitors.GetAll();
            foreach (var m in monitors)
                sb.AppendLine("Screen " + m.Number + ": " + m.DeviceName + "  id=" + m.Id + "  model=" + m.Model + "  bounds=" + m.Bounds +
                              "  orientation=" + m.Orientation + "  panel=" + m.PanelWidthCm + "x" + m.PanelHeightCm + " cm  primary=" + m.Primary);
            foreach (var b in Taskbar.All())
            {
                var screen = monitors.FirstOrDefault(m => m.DeviceName == b.ScreenDevice);
                sb.AppendLine("Taskbar (" + (b.Primary ? "main" : "secondary") + "): " + b.Rect + " on " + b.ScreenDevice +
                              (screen != null ? ", side=" + Edge.Names[Taskbar.EdgeOf(b, screen.Bounds)] : ""));
            }
            sb.AppendLine("Auto-hide: " + Taskbar.AutoHide);
            var c = Config.Load();
            sb.AppendLine("Settings: monitor=" + c.MonitorId + " physEdge=" + Edge.Names[c.PhysEdge] + " fraction=" + c.Fraction +
                          " panelHeightCm=" + c.PanelHeightCm + " enabled=" + c.Enabled + " taskbar=" + c.Taskbar +
                          " mouseGuard=" + c.MouseGuard + " autoRescue=" + c.AutoRescue);
            foreach (var m in monitors)
                if (string.Equals(m.Id, c.MonitorId, StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine("  -> black area on screen " + m.Number + ": " + Edge.Names[c.EdgeFor(m.Orientation)] + " side, " +
                                  Math.Round(c.Fraction * Edge.Across(m.Bounds, c.EdgeFor(m.Orientation))) + " px");
            string dir = Path.Combine(Path.GetTempPath(), "ScreenFit");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "diag.txt"), sb.ToString());
        }
    }
}
