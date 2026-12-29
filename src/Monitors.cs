using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenFit
{
    class MonitorInfo
    {
        public string DeviceName;     // \\.\DISPLAY1 - can change when screens are plugged in differently
        public string Id;             // e.g. FST2360#4&4991422&1&UID198195 - stable, and the name Windows uses for that screen's taskbar
        public string Model;          // name the monitor reports, e.g. "LG FHD"
        public Rectangle Bounds;
        public bool Primary;
        public int Orientation;       // 0 landscape, 1 portrait, 2 landscape flipped, 3 portrait flipped
        public int Number;
        public double PanelWidthCm, PanelHeightCm;   // picture size reported by the monitor (whole cm), 0 if unknown

        public string Label
        {
            get
            {
                string s = "Screen " + Number;
                if (!string.IsNullOrEmpty(Model)) s += "  \u2013  " + Model;
                s += "  \u2013  " + Bounds.Width + " \u00d7 " + Bounds.Height;
                if (Primary) s += "  (main)";
                return s;
            }
        }
    }

    static class Monitors
    {
        public static List<MonitorInfo> GetAll()
        {
            var edid = ReadMonitorDetails();
            var list = new List<MonitorInfo>();
            foreach (var s in Screen.AllScreens)
            {
                var m = new MonitorInfo { DeviceName = s.DeviceName, Bounds = s.Bounds, Primary = s.Primary };
                m.Orientation = GetOrientation(s.DeviceName);
                string pnp = PnpPath(s.DeviceName);     // DISPLAY\FST2360\4&4991422&1&UID198195
                if (pnp != null)
                {
                    var parts = pnp.Split('\\');
                    m.Id = parts.Length >= 3 ? parts[1] + "#" + parts[2] : pnp;
                    Details d;
                    if (edid.TryGetValue(pnp, out d))
                    {
                        m.Model = d.Name;
                        m.PanelWidthCm = d.WidthCm;
                        m.PanelHeightCm = d.HeightCm;
                    }
                    if (string.IsNullOrEmpty(m.Model) && parts.Length >= 2) m.Model = parts[1];
                }
                else m.Id = s.DeviceName;
                list.Add(m);
            }
            // main screen first, then left to right
            var ordered = list.OrderByDescending(x => x.Primary).ThenBy(x => x.Bounds.X).ThenBy(x => x.Bounds.Y).ToList();
            for (int i = 0; i < ordered.Count; i++) ordered[i].Number = i + 1;
            return ordered;
        }

        static string PnpPath(string adapterDevice)
        {
            var dd = new Native.DISPLAY_DEVICE();
            dd.cb = Marshal.SizeOf(dd);
            if (!Native.EnumDisplayDevices(adapterDevice, 0, ref dd, Native.EDD_GET_DEVICE_INTERFACE_NAME)) return null;
            string id = dd.DeviceID ?? "";
            // \\?\DISPLAY#FST2360#4&4991422&1&UID198195#{e6f07b5f-...}
            if (!id.StartsWith(@"\\?\")) return null;
            id = id.Substring(4);
            int brace = id.IndexOf("#{", StringComparison.Ordinal);
            if (brace > 0) id = id.Substring(0, brace);
            return id.Replace('#', '\\');
        }

        class Details { public string Name; public double WidthCm, HeightCm; }

        /// Name and physical size the monitors report about themselves (EDID), keyed by PnP path.
        static Dictionary<string, Details> ReadMonitorDetails()
        {
            var d = new Dictionary<string, Details>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var q = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
                foreach (ManagementObject o in q.Get())
                {
                    var raw = o["UserFriendlyName"] as ushort[];
                    if (raw != null)
                        Entry(d, o["InstanceName"] as string).Name =
                            new string(raw.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim();
                }
                using (var q = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, MaxHorizontalImageSize, MaxVerticalImageSize FROM WmiMonitorBasicDisplayParams"))
                foreach (ManagementObject o in q.Get())
                {
                    var e = Entry(d, o["InstanceName"] as string);
                    e.WidthCm = Convert.ToDouble(o["MaxHorizontalImageSize"]);
                    e.HeightCm = Convert.ToDouble(o["MaxVerticalImageSize"]);
                }
            }
            catch { }
            return d;
        }

        static Details Entry(Dictionary<string, Details> d, string instance)
        {
            string key = instance ?? "";
            int us = key.LastIndexOf('_');            // DISPLAY\FST2360\4&4991422&1&UID198195_0
            if (us > 0) key = key.Substring(0, us);
            Details e;
            if (!d.TryGetValue(key, out e)) { e = new Details(); d[key] = e; }
            return e;
        }

        static Native.DEVMODE NewDevMode()
        {
            var dm = new Native.DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(Native.DEVMODE));
            return dm;
        }

        public static int GetOrientation(string device)
        {
            var dm = NewDevMode();
            return Native.EnumDisplaySettings(device, Native.ENUM_CURRENT_SETTINGS, ref dm) ? dm.dmDisplayOrientation & 3 : 0;
        }

        /// Turns the picture of one screen, like Settings > Display > Display orientation.
        public static bool SetOrientation(string device, int orientation, out string error)
        {
            error = null;
            var dm = NewDevMode();
            if (!Native.EnumDisplaySettings(device, Native.ENUM_CURRENT_SETTINGS, ref dm)) { error = "Could not read this screen's settings."; return false; }
            int current = dm.dmDisplayOrientation & 3;
            if (current == orientation) return true;
            if (current % 2 != orientation % 2)
            {
                int w = dm.dmPelsWidth; dm.dmPelsWidth = dm.dmPelsHeight; dm.dmPelsHeight = w;
            }
            dm.dmDisplayOrientation = orientation;
            dm.dmFields = Native.DM_DISPLAYORIENTATION | Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT;
            int r = Native.ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, Native.CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (r != 0) { error = "Windows could not turn this screen (code " + r + "). Your graphics driver may not support it."; return false; }
            return true;
        }
    }
}
