using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ScreenFit
{
    enum TaskbarMode { Automatic = 0, Top = 1, Bottom = 2, Left = 3, Right = 4, Hide = 5, Leave = 6 }

    /// Settings, kept in %APPDATA%\ScreenFit\settings.ini.
    class Config
    {
        public string MonitorId = "";
        // The damage is a property of the panel, so it is stored for the panel in landscape position
        // and turned with the picture. A side marked in another orientation can override that.
        public int PhysEdge = Edge.Bottom;
        public int BaseOrientation = 0;
        public int[] EdgeOverride = { -1, -1, -1, -1 };
        public double Fraction = 0;          // black strip thickness / screen size across that side
        public double PanelHeightCm = 0;     // height of the picture with the screen in landscape position
        public bool Enabled = false;
        public TaskbarMode Taskbar = TaskbarMode.Automatic;
        public bool MouseGuard = true;
        public bool AutoRescue = true;
        public bool OpenAtStartup = false;
        public bool AutostartInitialized = false;
        public string TaskbarFailKey = "";

        public bool IsMeasured { get { return Fraction > 0; } }

        public int EdgeFor(int orientation)
        {
            orientation &= 3;
            int o = EdgeOverride[orientation];
            return o >= 0 ? o : Edge.Rotate(PhysEdge, orientation);
        }

        public void SetEdge(int orientation, int edge)
        {
            orientation &= 3;
            if (orientation == BaseOrientation || !IsMeasured)
            {
                PhysEdge = Edge.Rotate(edge, -orientation);
                BaseOrientation = orientation;
                for (int i = 0; i < 4; i++) EdgeOverride[i] = -1;
            }
            else
            {
                EdgeOverride[orientation] = edge == Edge.Rotate(PhysEdge, orientation) ? -1 : edge;
            }
        }

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenFit"); } }
        static string IniPath { get { return Path.Combine(Dir, "settings.ini"); } }
        static string OldPath { get { return Path.Combine(Dir, "settings.txt"); } }
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (File.Exists(IniPath))
                {
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var line in File.ReadAllLines(IniPath))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) map[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
                    c.MonitorId = Get(map, "MonitorId", "");
                    c.PhysEdge = int.Parse(Get(map, "PhysEdge", "3")) & 3;
                    c.BaseOrientation = int.Parse(Get(map, "BaseOrientation", "0")) & 3;
                    var ov = Get(map, "EdgeOverride", "-1,-1,-1,-1").Split(',');
                    for (int i = 0; i < 4 && i < ov.Length; i++) c.EdgeOverride[i] = Math.Max(-1, Math.Min(3, int.Parse(ov[i])));
                    c.Fraction = double.Parse(Get(map, "Fraction", "0"), Inv);
                    c.PanelHeightCm = double.Parse(Get(map, "PanelHeightCm", "0"), Inv);
                    c.Enabled = Get(map, "Enabled", "0") == "1";
                    c.Taskbar = (TaskbarMode)Math.Max(0, Math.Min(6, int.Parse(Get(map, "Taskbar", "0"))));
                    c.MouseGuard = Get(map, "MouseGuard", "1") == "1";
                    c.AutoRescue = Get(map, "AutoRescue", "1") == "1";
                    c.OpenAtStartup = Get(map, "OpenAtStartup", "0") == "1";
                    c.AutostartInitialized = Get(map, "AutostartInitialized", "0") == "1";
                    c.TaskbarFailKey = Get(map, "TaskbarFailKey", "");
                }
                else if (File.Exists(OldPath))
                {
                    // first version: "pixels|screen height cm|enabled|..." measured on the main screen's bottom
                    var p = File.ReadAllText(OldPath).Trim().Split('|');
                    int px = int.Parse(p[0]);
                    var main = Screen.PrimaryScreen.Bounds;
                    c.PhysEdge = Edge.Bottom;
                    c.Fraction = px / (double)main.Height;
                    if (p.Length > 1) c.PanelHeightCm = double.Parse(p[1], Inv);
                    c.Save();
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(IniPath, new[]
                {
                    "MonitorId=" + MonitorId,
                    "PhysEdge=" + PhysEdge,
                    "BaseOrientation=" + BaseOrientation,
                    "EdgeOverride=" + string.Join(",", EdgeOverride.Select(x => x.ToString(Inv))),
                    "Fraction=" + Fraction.ToString("R", Inv),
                    "PanelHeightCm=" + PanelHeightCm.ToString("R", Inv),
                    "Enabled=" + (Enabled ? "1" : "0"),
                    "Taskbar=" + (int)Taskbar,
                    "MouseGuard=" + (MouseGuard ? "1" : "0"),
                    "AutoRescue=" + (AutoRescue ? "1" : "0"),
                    "OpenAtStartup=" + (OpenAtStartup ? "1" : "0"),
                    "AutostartInitialized=" + (AutostartInitialized ? "1" : "0"),
                    "TaskbarFailKey=" + TaskbarFailKey,
                });
            }
            catch { }
        }

        public static void DeleteAll()
        {
            try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
        }

        static string Get(Dictionary<string, string> map, string key, string fallback)
        {
            string v;
            return map.TryGetValue(key, out v) && v.Length > 0 ? v : fallback;
        }
    }
}
