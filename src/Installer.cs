using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenFit
{
    /// Installs ScreenFit for the current user: %LOCALAPPDATA%\Programs\ScreenFit, a Start menu entry,
    /// an entry in Settings > Apps (for uninstalling) and "start with Windows".
    static class Installer
    {
        public const string Version = "2.0.0";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenFit";

        public static string Dir
        {
            get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), "ScreenFit"); }
        }
        public static string Exe { get { return Path.Combine(Dir, "ScreenFit.exe"); } }
        static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ScreenFit.lnk"); } }

        public static bool RunningInstalledCopy
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); }
        }

        public static bool SameAsInstalled()
        {
            try
            {
                var a = File.ReadAllBytes(Application.ExecutablePath);
                var b = File.ReadAllBytes(Exe);
                return a.Length == b.Length && a.SequenceEqual(b);
            }
            catch { return false; }
        }

        public static void Install()
        {
            Directory.CreateDirectory(Dir);
            // an older copy that was just asked to close may still hold the file for a moment
            for (int attempt = 0; ; attempt++)
            {
                try { File.Copy(Application.ExecutablePath, Exe, true); break; }
                catch (IOException) { if (attempt >= 20) throw; Thread.Sleep(300); }
                catch (UnauthorizedAccessException) { if (attempt >= 20) throw; Thread.Sleep(300); }
            }
            try { CreateShortcut(Shortcut, Exe); } catch { }
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "ScreenFit");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "ScreenFit");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + Exe + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + Exe + "\" /uninstall /quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024) + 1, RegistryValueKind.DWord);
            }
            if (Autostart) Autostart = true;   // point "start with Windows" at the installed copy
        }

        public static bool Autostart
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("ScreenFit") != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("ScreenFit", "\"" + (File.Exists(Exe) ? Exe : Application.ExecutablePath) + "\" /background");
                    else k.DeleteValue("ScreenFit", false);
                }
            }
        }

        static void CreateShortcut(string lnk, string target)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            try
            {
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                var st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Keep a damaged part of the screen free" });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        /// "ScreenFit.exe /uninstall"
        public static void Uninstall(bool quiet)
        {
            if (!quiet && MessageBox.Show(
                    "Remove ScreenFit from this PC?\n\nThe taskbar stays where it is now. ExplorerPatcher, if it was installed, " +
                    "also stays - you can remove it in Settings > Apps.",
                    "ScreenFit", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            // close a running ScreenFit first (it gives the taskbar back if it had hidden it)
            Program.Signal(Program.QuitEventName);
            using (var m = new Mutex(false, Program.MutexName))
            {
                try { if (m.WaitOne(10000)) m.ReleaseMutex(); }
                catch (AbandonedMutexException) { }
            }

            Autostart = false;
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            try { File.Delete(Shortcut); } catch { }
            Config.DeleteAll();
            if (Directory.Exists(Dir))
            {
                // a running program can't delete itself: remove the folder a moment after this one exits
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + Dir + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetTempPath(),
                });
            }
            if (!quiet) MessageBox.Show("ScreenFit has been removed.", "ScreenFit", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
