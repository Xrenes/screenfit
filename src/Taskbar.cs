using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenFit
{
    /// Finds, hides and moves the Windows taskbars, and sets up ExplorerPatcher on Windows 11.
    static class Taskbar
    {
        public class Bar
        {
            public IntPtr Handle;
            public bool Primary;
            public Rectangle Rect;
            public string ScreenDevice;
        }

        const string ExplorerKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\";
        const string ExplorerPatcherKey = @"Software\ExplorerPatcher";
        // TrayUI::_HandleTrayPrivateSettingMessage in the Windows 10 taskbar - what the Settings app and
        // ExplorerPatcher's own settings use to move the taskbar without restarting Explorer.
        const int TrayPrivateSetting = Native.WM_USER + 0x1CA;
        const int TraySetPosition = 6;
        const int ExitExplorer = Native.WM_USER + 436;   // "Exit Explorer" from the taskbar's hidden menu

        // ---------------------------------------------------------------- Windows / ExplorerPatcher

        static int build = -1;
        public static int WindowsBuild
        {
            get
            {
                if (build < 0)
                {
                    build = 0;
                    try
                    {
                        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                            int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out build);
                    }
                    catch { }
                }
                return build;
            }
        }

        public static bool IsWindows11 { get { return WindowsBuild >= 22000; } }

        static string ProgramFiles64
        {
            get { return Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); }
        }

        public static string ExplorerPatcherDir { get { return Path.Combine(ProgramFiles64, "ExplorerPatcher"); } }

        public static bool ExplorerPatcherInstalled
        {
            get { return Directory.Exists(ExplorerPatcherDir); }
        }

        /// ExplorerPatcher's own settings window (what its "Properties" menu opens).
        public static string OpenExplorerPatcherSettings()
        {
            string gui = Path.Combine(ExplorerPatcherDir, "ep_gui.dll");
            if (!File.Exists(gui)) return "ExplorerPatcher's settings were not found. Is it installed?";
            string rundll = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "rundll32.exe");
            try { Process.Start(new ProcessStartInfo(rundll, "\"" + gui + "\",ZZGUI") { UseShellExecute = false }); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        /// Starts ExplorerPatcher's own uninstaller (it asks for permission and confirmation itself).
        public static string UninstallExplorerPatcher()
        {
            string setup = Path.Combine(ExplorerPatcherDir, "ep_setup.exe");
            if (!File.Exists(setup)) return "ExplorerPatcher's uninstaller was not found. You can remove it in Settings \u203a Apps.";
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(setup, "/uninstall") { UseShellExecute = true, Verb = "runas" }))
                    p.WaitForExit();
                return null;
            }
            catch (Win32Exception ex) { return ex.NativeErrorCode == 1223 ? "Cancelled." : ex.Message; }
        }

        /// ExplorerPatcher's "Primary taskbar alignment" values, in the order ScreenFit shows them.
        public static readonly int[] AlignValues = { 3, 1, 0 };
        public static readonly string[] AlignNames = { "Centered, with the Start button", "Centered, Start button at the side", "At the side (classic)" };

        /// Where the Start button and app icons sit on the taskbar (applied to all screens).
        public static int Alignment
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(ExplorerPatcherKey))
                        return k == null ? 0 : Convert.ToInt32(k.GetValue("OldTaskbarAl", 0));
                }
                catch { return 0; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ExplorerPatcherKey))
                {
                    k.SetValue("OldTaskbarAl", value, RegistryValueKind.DWord);
                    k.SetValue("MMOldTaskbarAl", value, RegistryValueKind.DWord);
                }
            }
        }

        /// "Lock the taskbar" of the Windows 10 style taskbar. Unlocked, you can drag it to any side yourself.
        public static bool Locked
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(ExplorerKey + "Advanced"))
                        return k == null || Convert.ToInt32(k.GetValue("TaskbarSizeMove", 0)) == 0;
                }
                catch { return true; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ExplorerKey + "Advanced"))
                    k.SetValue("TaskbarSizeMove", value ? 0 : 1, RegistryValueKind.DWord);
                IntPtr r;
                Native.SendMessageTimeoutText(Native.HWND_BROADCAST, Native.WM_SETTINGCHANGE, IntPtr.Zero, "TraySettings",
                    Native.SMTO_ABORTIFHUNG, 3000, out r);
            }
        }

        /// ExplorerPatcher's taskbar style: 0 Windows 11, 1 Windows 10, 2 Windows 10 (ExplorerPatcher) - its default.
        public static int ExplorerPatcherStyle
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(ExplorerPatcherKey))
                    {
                        object v = k == null ? null : k.GetValue("OldTaskbar");
                        if (v != null) return Convert.ToInt32(v);
                    }
                }
                catch { }
                return 2;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ExplorerPatcherKey))
                    k.SetValue("OldTaskbar", value, RegistryValueKind.DWord);
            }
        }

        /// True when the taskbar can sit on any side: Windows 10, or Windows 11 with ExplorerPatcher's Windows 10 taskbar.
        public static bool CanMove
        {
            get { return !IsWindows11 || (ExplorerPatcherInstalled && !Windows11TaskbarRunning); }
        }

        /// The Windows 11 taskbar is drawn with XAML; the Windows 10 style taskbar (Windows 10, or ExplorerPatcher) is not.
        /// (Both contain the old ReBarWindow32 parts, so those say nothing.)
        public static bool Windows11TaskbarRunning
        {
            get
            {
                var tray = Native.FindWindow("Shell_TrayWnd", null);
                if (tray == IntPtr.Zero || !IsWindows11) return false;
                bool found = false;
                Native.EnumChildWindows(tray, (h, l) =>
                {
                    if (Native.ClassOf(h) == "Windows.UI.Composition.DesktopWindowContentBridge") { found = true; return false; }
                    return true;
                }, IntPtr.Zero);
                return found;
            }
        }

        // ---------------------------------------------------------------- finding taskbars

        public static List<Bar> All()
        {
            var list = new List<Bar>();
            var main = Native.FindWindow("Shell_TrayWnd", null);
            if (main != IntPtr.Zero) list.Add(Make(main, true));
            Native.EnumWindows((h, l) =>
            {
                if (Native.ClassOf(h) == "Shell_SecondaryTrayWnd") list.Add(Make(h, false));
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static Bar Make(IntPtr h, bool primary)
        {
            Native.RECT r;
            Native.GetWindowRect(h, out r);
            return new Bar { Handle = h, Primary = primary, Rect = r.ToRectangle(), ScreenDevice = Screen.FromHandle(h).DeviceName };
        }

        /// The taskbar shown on this screen, or null if it has none.
        public static Bar OnScreen(string device)
        {
            if (device == null) return null;
            return All().FirstOrDefault(b => b.ScreenDevice == device);
        }

        public static int EdgeOf(Bar b, Rectangle screen)
        {
            var r = b.Rect;
            if (r.Width >= r.Height)
                return r.Top + r.Height / 2 < screen.Top + screen.Height / 2 ? Edge.Top : Edge.Bottom;
            return r.Left + r.Width / 2 < screen.Left + screen.Width / 2 ? Edge.Left : Edge.Right;
        }

        // ---------------------------------------------------------------- hiding

        static bool autoHideChanged, autoHideBefore;

        static Native.APPBARDATA Data(IntPtr h)
        {
            var d = new Native.APPBARDATA();
            d.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(d);
            d.hWnd = h;
            return d;
        }

        public static bool AutoHide
        {
            get
            {
                var d = Data(Native.FindWindow("Shell_TrayWnd", null));
                return (Native.SHAppBarMessage(Native.ABM_GETSTATE, ref d).ToInt32() & Native.ABS_AUTOHIDE) != 0;
            }
            set
            {
                var d = Data(Native.FindWindow("Shell_TrayWnd", null));
                d.lParam = (IntPtr)(value ? Native.ABS_AUTOHIDE : 0);
                Native.SHAppBarMessage(Native.ABM_SETSTATE, ref d);
            }
        }

        /// Hides the taskbar of one screen. If it is outside the black strip it is also set to auto-hide,
        /// so it stops taking space (inside the strip that space is lost anyway).
        public static void Hide(string device, Rectangle screen, int blackEdge)
        {
            var b = OnScreen(device);
            if (b == null) return;
            if (Native.IsWindowVisible(b.Handle)) Native.ShowWindow(b.Handle, Native.SW_HIDE);
            if (!autoHideChanged && EdgeOf(b, screen) != blackEdge)
            {
                autoHideBefore = AutoHide;
                if (!autoHideBefore) AutoHide = true;
                autoHideChanged = true;
            }
        }

        public static void Unhide()
        {
            foreach (var b in All())
                if (!Native.IsWindowVisible(b.Handle)) Native.ShowWindow(b.Handle, Native.SW_SHOWNA);
            if (autoHideChanged)
            {
                if (!autoHideBefore) AutoHide = false;
                autoHideChanged = false;
            }
        }

        // ---------------------------------------------------------------- moving

        /// Moves the taskbar of this screen to a side. Returns true once it is there.
        public static bool Move(MonitorInfo screen, int edge, bool allowExplorerRestart)
        {
            var b = OnScreen(screen.DeviceName);
            if (b == null) return false;
            if (EdgeOf(b, screen.Bounds) == edge) return true;

            // 1. live, without restarting anything
            IntPtr result;
            if (b.Primary)
                Native.SendMessageTimeout(b.Handle, TrayPrivateSetting, (IntPtr)TraySetPosition, (IntPtr)edge,
                    Native.SMTO_ABORTIFHUNG, 5000, out result);
            else if (WriteSavedEdge(false, screen.Id, edge))
                Native.SendMessageTimeoutText(Native.HWND_BROADCAST, Native.WM_SETTINGCHANGE, IntPtr.Zero, "TraySettings",
                    Native.SMTO_ABORTIFHUNG, 3000, out result);
            if (WaitForEdge(screen, edge, 4000)) return true;
            if (!allowExplorerRestart) return false;

            // 2. store the side where Explorer reads it at start-up, and restart Explorer
            RestartExplorer(() => WriteSavedEdge(b.Primary, screen.Id, edge));
            return WaitForEdge(screen, edge, 10000);
        }

        static bool WaitForEdge(MonitorInfo screen, int edge, int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (true)
            {
                var b = OnScreen(screen.DeviceName);
                if (b != null && EdgeOf(b, screen.Bounds) == edge) return true;
                if (DateTime.UtcNow > until) return false;
                Thread.Sleep(250);
            }
        }

        /// Explorer keeps each taskbar's side in byte 12 of a record under ...\Explorer\StuckRects3 (main taskbar)
        /// and MMStuckRects3 (one value per screen). ExplorerPatcher redirects these to the "Legacy" keys.
        static bool WriteSavedEdge(bool primary, string monitorId, int edge)
        {
            string suffix = IsWindows11 ? "Legacy" : "3";
            string name = primary ? "StuckRects" + suffix : "MMStuckRects" + suffix;
            using (var k = Registry.CurrentUser.CreateSubKey(ExplorerKey + name))
            {
                if (primary)
                {
                    var data = k.GetValue("Settings") as byte[] ?? CopyFrom("StuckRects3", "Settings");
                    if (data == null || data.Length < 16) return false;
                    data[12] = (byte)edge;
                    k.SetValue("Settings", data, RegistryValueKind.Binary);
                    return true;
                }
                string valueName = k.GetValueNames().FirstOrDefault(n => string.Equals(n, monitorId, StringComparison.OrdinalIgnoreCase)) ?? monitorId;
                var rec = k.GetValue(valueName) as byte[] ?? CopyFrom("MMStuckRects3", valueName);
                if (rec == null || rec.Length < 16) return false;
                rec[12] = (byte)edge;
                k.SetValue(valueName, rec, RegistryValueKind.Binary);
                return true;
            }
        }

        static byte[] CopyFrom(string key, string value)
        {
            if (!IsWindows11) return null;
            using (var src = Registry.CurrentUser.OpenSubKey(ExplorerKey + key))
            {
                if (src == null) return null;
                string match = src.GetValueNames().FirstOrDefault(n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase));
                return match == null ? null : src.GetValue(match) as byte[];
            }
        }

        public static void RestartExplorer(Action whileStopped)
        {
            var tray = Native.FindWindow("Shell_TrayWnd", null);
            Process shell = null;
            if (tray != IntPtr.Zero)
            {
                int pid;
                Native.GetWindowThreadProcessId(tray, out pid);
                try { shell = Process.GetProcessById(pid); } catch { }
                Native.PostMessage(tray, ExitExplorer, IntPtr.Zero, IntPtr.Zero);
            }
            if (shell != null && !shell.WaitForExit(8000))
            {
                try { shell.Kill(); shell.WaitForExit(5000); } catch { }
            }
            if (whileStopped != null) { try { whileStopped(); } catch { } }
            Thread.Sleep(800);
            if (Native.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero)
            {
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false });
            }
            WaitForTaskbar(30000);
            Thread.Sleep(1500);
        }

        public static bool WaitForTaskbar(int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until)
            {
                if (Native.FindWindow("Shell_TrayWnd", null) != IntPtr.Zero) return true;
                Thread.Sleep(300);
            }
            return false;
        }

        // ---------------------------------------------------------------- installing ExplorerPatcher

        public static string DownloadExplorerPatcher()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            string arch = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432")
                           ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "").ToUpperInvariant();
            string asset = arch == "ARM64" ? "ep_setup_arm64.exe" : "ep_setup.exe";
            // A brand-new, randomly named folder each time, so nothing can be planted in it beforehand.
            string dir = Path.Combine(Path.GetTempPath(), "ScreenFit-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(dir)) throw new IOException("Temporary folder already exists.");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, asset);
            using (var wc = new WebClient())
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "ScreenFit";
                byte[] data = wc.DownloadData("https://github.com/valinet/ExplorerPatcher/releases/latest/download/" + asset);
                using (var sha = System.Security.Cryptography.SHA256.Create()) downloadedHash = sha.ComputeHash(data);
                using (var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) fs.Write(data, 0, data.Length);
            }
            return file;
        }

        static byte[] downloadedHash;   // SHA-256 of what came from GitHub over HTTPS

        /// Runs the ExplorerPatcher installer; Windows asks the user for permission. Returns null on success.
        public static string RunInstaller(string file)
        {
            try
            {
                // Hold the file open (others may read, but not change or delete it) until the elevated
                // installer has started, so it cannot be swapped between download and launch.
                using (var guard = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    // Through the locked handle, check the file is exactly what was downloaded.
                    byte[] now;
                    using (var sha = System.Security.Cryptography.SHA256.Create()) now = sha.ComputeHash(guard);
                    if (downloadedHash == null || !System.Linq.Enumerable.SequenceEqual(now, downloadedHash))
                        return "The downloaded installer was changed on disk, so ScreenFit did not run it.";
                using (var p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas" }))
                {
                    guard.Dispose();
                    p.WaitForExit();
                    int code = 0;
                    try { code = p.ExitCode; } catch { }
                    if (code != 0) return "The ExplorerPatcher installer stopped (code " + code + ").";
                }
                }
            }
            catch (Win32Exception ex)
            {
                return ex.NativeErrorCode == 1223 ? "The installation was cancelled." : ex.Message;
            }
            if (!WaitForTaskbar(60000)) return "The taskbar did not come back after the installation.";
            Thread.Sleep(4000);
            return ExplorerPatcherInstalled ? null : "ExplorerPatcher does not seem to be installed.";
        }
    }
}
