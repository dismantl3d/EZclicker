using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace ARKworks
{
    sealed class Hotkey
    {
        public const int Ctrl = 1, Shift = 2, Alt = 4;
        public readonly int Vk;
        public readonly int Mouse;
        public readonly int Mods;
        public Hotkey(int vk, int mouse, int mods) { Vk = vk; Mouse = mouse; Mods = mods; }

        public override string ToString()
        {
            string s = "";
            if ((Mods & Ctrl) != 0) s += "Ctrl+";
            if ((Mods & Shift) != 0) s += "Shift+";
            if ((Mods & Alt) != 0) s += "Alt+";
            if (Mouse != 0)
            {
                if (Mouse == 3) s += "Mouse 3 (Middle)";
                else if (Mouse == 4) s += "Mouse 4 (Back)";
                else s += "Mouse 5 (Forward)";
            }
            else s += ((Keys)Vk).ToString();
            return s;
        }

        public string Serialize() { return Vk + "," + Mouse + "," + Mods; }

        public static Hotkey Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string[] p = s.Split(',');
            int vk, mouse, mods;
            if (p.Length != 3 || !int.TryParse(p[0], out vk) || !int.TryParse(p[1], out mouse) || !int.TryParse(p[2], out mods)) return null;
            if (vk == 0 && mouse == 0) return null;
            return new Hotkey(vk, mouse, mods);
        }
    }

    sealed class Binding
    {
        public readonly string Id;
        public readonly Hotkey Key;
        public Binding(string id, Hotkey key) { Id = id; Key = key; }
    }

    sealed class MacroEvent
    {
        public long T;
        public int Kind;
        public int Code;
        public int X, Y;
    }

    sealed class Macro
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "Macro";
        public Hotkey Key;
        public int Repeat = 1;
        public int SpeedPct = 100;
        public bool UsePos = true;
        public List<MacroEvent> Events = new List<MacroEvent>();

        public Macro Clone()
        {
            Macro m = new Macro();
            m.Id = Id; m.Name = Name; m.Key = Key; m.Repeat = Repeat; m.SpeedPct = SpeedPct; m.UsePos = UsePos;
            foreach (MacroEvent e in Events)
            {
                MacroEvent c = new MacroEvent();
                c.T = e.T; c.Kind = e.Kind; c.Code = e.Code; c.X = e.X; c.Y = e.Y;
                m.Events.Add(c);
            }
            return m;
        }
    }

    sealed class ActionRow
    {
        public string Time;
        public string Text;
        public int[] Indices;
    }

    static class Store
    {
        const long HoldThresholdMs = 300;

        static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ARKworks AutoClicker"); }
        }
        static string SettingsPath { get { return Path.Combine(Dir, "settings.txt"); } }
        static string MacrosPath { get { return Path.Combine(Dir, "macros.txt"); } }

        public static Dictionary<string, string> LoadSettings()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            try
            {
                if (!File.Exists(SettingsPath)) return d;
                foreach (string line in File.ReadAllLines(SettingsPath))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                }
            }
            catch { }
            return d;
        }

        public static void SaveSettings(Dictionary<string, string> d)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> kv in d) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(SettingsPath, lines.ToArray());
            }
            catch { }
        }

        public static int GetInt(Dictionary<string, string> d, string key, int def)
        {
            string s; int v;
            if (d.TryGetValue(key, out s) && int.TryParse(s, out v)) return v;
            return def;
        }

        public static List<Macro> LoadMacros()
        {
            List<Macro> list = new List<Macro>();
            try
            {
                if (!File.Exists(MacrosPath)) return list;
                Macro cur = null;
                foreach (string line in File.ReadAllLines(MacrosPath))
                {
                    string[] p = line.Split('|');
                    if (p[0] == "M" && p.Length >= 9)
                    {
                        cur = new Macro();
                        cur.Id = p[1];
                        cur.Name = p[2];
                        int vk, mouse, mods, rep, spd, pos;
                        int.TryParse(p[3], out vk); int.TryParse(p[4], out mouse); int.TryParse(p[5], out mods);
                        int.TryParse(p[6], out rep); int.TryParse(p[7], out spd); int.TryParse(p[8], out pos);
                        cur.Key = (vk != 0 || mouse != 0) ? new Hotkey(vk, mouse, mods) : null;
                        cur.Repeat = Math.Max(0, rep);
                        cur.SpeedPct = (spd >= 10 && spd <= 1000) ? spd : 100;
                        cur.UsePos = pos != 0;
                        list.Add(cur);
                    }
                    else if (p[0] == "E" && p.Length >= 6 && cur != null)
                    {
                        MacroEvent e = new MacroEvent();
                        long t; int kind, code, x, y;
                        long.TryParse(p[1], out t); int.TryParse(p[2], out kind); int.TryParse(p[3], out code);
                        int.TryParse(p[4], out x); int.TryParse(p[5], out y);
                        e.T = t; e.Kind = kind; e.Code = code; e.X = x; e.Y = y;
                        cur.Events.Add(e);
                    }
                }
            }
            catch { }
            return list;
        }

        public static void SaveMacros(List<Macro> macros)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                List<string> lines = new List<string>();
                foreach (Macro m in macros)
                {
                    Hotkey h = m.Key;
                    lines.Add("M|" + m.Id + "|" + m.Name.Replace('|', ' ') + "|" + (h == null ? 0 : h.Vk) + "|" + (h == null ? 0 : h.Mouse)
                        + "|" + (h == null ? 0 : h.Mods) + "|" + m.Repeat + "|" + m.SpeedPct + "|" + (m.UsePos ? 1 : 0));
                    foreach (MacroEvent e in m.Events)
                        lines.Add("E|" + e.T + "|" + e.Kind + "|" + e.Code + "|" + e.X + "|" + e.Y);
                }
                File.WriteAllLines(MacrosPath, lines.ToArray());
            }
            catch { }
        }

        static string InputName(MacroEvent e)
        {
            if (e.Kind < 2) return ((Keys)e.Code).ToString();
            switch (e.Code)
            {
                case 1: return "Left Click";
                case 2: return "Right Click";
                case 3: return "Middle Click";
                case 4: return "Mouse 4";
                default: return "Mouse 5";
            }
        }

        static string Dur(long ms)
        {
            if (ms < 1000) return ms + " ms";
            return (ms / 1000.0).ToString("0.00") + " s";
        }

        static ActionRow Row(long t, string text, int[] idx)
        {
            ActionRow r = new ActionRow();
            r.Time = (t / 1000.0).ToString("0.00") + "s";
            r.Text = text;
            r.Indices = idx;
            return r;
        }

        public static List<ActionRow> Describe(List<MacroEvent> ev)
        {
            List<ActionRow> rows = new List<ActionRow>();
            bool[] used = new bool[ev.Count];
            for (int i = 0; i < ev.Count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                MacroEvent e = ev[i];
                bool isDown = (e.Kind == 0 || e.Kind == 2);
                if (!isDown)
                {
                    rows.Add(Row(e.T, "Release " + InputName(e), new int[] { i }));
                    continue;
                }
                int upKind = e.Kind + 1, j = -1;
                for (int k = i + 1; k < ev.Count; k++)
                {
                    if (!used[k] && ev[k].Kind == upKind && ev[k].Code == e.Code) { j = k; break; }
                }
                if (j < 0)
                {
                    rows.Add(Row(e.T, "Press down " + InputName(e), new int[] { i }));
                    continue;
                }
                used[j] = true;
                long d = ev[j].T - e.T;
                bool isHold = d >= HoldThresholdMs;
                string text;
                if (e.Kind == 0)
                    text = isHold ? "Hold " + InputName(e) + " for " + Dur(d) : "Press " + InputName(e);
                else
                    text = (isHold ? "Hold " + InputName(e) + " for " + Dur(d) : InputName(e)) + " at (" + e.X + ", " + e.Y + ")";
                rows.Add(Row(e.T, text, new int[] { i, j }));
            }
            return rows;
        }
    }
}
