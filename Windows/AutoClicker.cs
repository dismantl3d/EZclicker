using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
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
    }

    static class Native
    {
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public MOUSEINPUT mi; }

        public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
        public const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        public const int WM_MBUTTONDOWN = 0x207, WM_MBUTTONUP = 0x208, WM_XBUTTONDOWN = 0x20B, WM_XBUTTONUP = 0x20C;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        public static extern bool SetProcessInformation(IntPtr h, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, int size);

        public static void DisablePowerThrottling()
        {
            try
            {
                PROCESS_POWER_THROTTLING_STATE s = new PROCESS_POWER_THROTTLING_STATE();
                s.Version = 1;
                s.ControlMask = 0x1 | 0x4;
                s.StateMask = 0;
                SetProcessInformation(GetCurrentProcess(), 4, ref s, Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
            }
            catch { }
        }

        [DllImport("winmm.dll")]
        public static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")]
        public static extern uint timeEndPeriod(uint ms);
    }

    static class Hooks
    {
        static Native.HookProc kbProc = KbCallback;
        static Native.HookProc msProc = MsCallback;
        static IntPtr kbHook, msHook;

        public static volatile Hotkey Bound;
        public static volatile bool Capturing;
        public static volatile bool MasterOn = true;

        public static Action<Hotkey> OnCaptured;
        public static Action OnCaptureCancelled;
        public static Action OnToggle;
        public static Action OnEmergency;

        static readonly bool[] keyDown = new bool[256];
        static readonly bool[] keySwallowed = new bool[256];
        static readonly bool[] msSwallowed = new bool[6];
        static long lastEsc;

        public static void Start()
        {
            Thread t = new Thread(delegate ()
            {
                IntPtr mod = Native.GetModuleHandle(null);
                kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, kbProc, mod, 0);
                msHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, msProc, mod, 0);
                Application.Run();
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public static void Stop()
        {
            if (kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(kbHook);
            if (msHook != IntPtr.Zero) Native.UnhookWindowsHookEx(msHook);
            kbHook = msHook = IntPtr.Zero;
        }

        static int CurrentMods()
        {
            int m = 0;
            if ((Native.GetAsyncKeyState(0x11) & 0x8000) != 0) m |= Hotkey.Ctrl;
            if ((Native.GetAsyncKeyState(0x10) & 0x8000) != 0) m |= Hotkey.Shift;
            if ((Native.GetAsyncKeyState(0x12) & 0x8000) != 0) m |= Hotkey.Alt;
            return m;
        }

        static bool IsModifierKey(int vk)
        {
            return vk == 0x10 || vk == 0x11 || vk == 0x12 || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C;
        }

        static IntPtr KbCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
            try
            {
                Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                int msg = wParam.ToInt32();
                bool injected = (k.flags & 0x10) != 0;
                int vk = (int)k.vkCode & 0xFF;
                bool down = (msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN);
                bool up = (msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP);

                if (!injected)
                {
                    if (up)
                    {
                        keyDown[vk] = false;
                        if (keySwallowed[vk]) { keySwallowed[vk] = false; return (IntPtr)1; }
                    }
                    else if (down)
                    {
                        bool repeat = keyDown[vk];
                        keyDown[vk] = true;

                        if (vk == 0x1B && !repeat)
                        {
                            long now = Environment.TickCount;
                            if (lastEsc != 0 && now - lastEsc <= 500)
                            {
                                lastEsc = 0;
                                Capturing = false;
                                Action a = OnEmergency; if (a != null) a();
                            }
                            else lastEsc = now;
                        }

                        if (Capturing)
                        {
                            keySwallowed[vk] = true;
                            if (!repeat)
                            {
                                if (vk == 0x1B) { Capturing = false; Action c = OnCaptureCancelled; if (c != null) c(); }
                                else if (!IsModifierKey(vk))
                                {
                                    Capturing = false;
                                    Action<Hotkey> cb = OnCaptured;
                                    if (cb != null) cb(new Hotkey(vk, 0, CurrentMods()));
                                }
                            }
                            return (IntPtr)1;
                        }

                        Hotkey h = Bound;
                        if (MasterOn && h != null && h.Vk == vk && h.Mods == CurrentMods())
                        {
                            keySwallowed[vk] = true;
                            if (!repeat) { Action t = OnToggle; if (t != null) t(); }
                            return (IntPtr)1;
                        }
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
        }

        static IntPtr MsCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
            try
            {
                int msg = wParam.ToInt32();
                if (msg == Native.WM_MBUTTONDOWN || msg == Native.WM_MBUTTONUP || msg == Native.WM_XBUTTONDOWN || msg == Native.WM_XBUTTONUP)
                {
                    Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    if ((m.flags & 1) == 0)
                    {
                        int btn;
                        if (msg == Native.WM_MBUTTONDOWN || msg == Native.WM_MBUTTONUP) btn = 3;
                        else btn = (((m.mouseData >> 16) & 0xFFFF) == 1) ? 4 : 5;
                        bool down = (msg == Native.WM_MBUTTONDOWN || msg == Native.WM_XBUTTONDOWN);

                        if (!down)
                        {
                            if (msSwallowed[btn]) { msSwallowed[btn] = false; return (IntPtr)1; }
                        }
                        else if (Capturing)
                        {
                            Capturing = false;
                            msSwallowed[btn] = true;
                            Action<Hotkey> cb = OnCaptured;
                            if (cb != null) cb(new Hotkey(0, btn, CurrentMods()));
                            return (IntPtr)1;
                        }
                        else
                        {
                            Hotkey h = Bound;
                            if (MasterOn && h != null && h.Mouse == btn && h.Mods == CurrentMods())
                            {
                                msSwallowed[btn] = true;
                                Action t = OnToggle; if (t != null) t();
                                return (IntPtr)1;
                            }
                        }
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
        }
    }

    static class Clicker
    {
        public static volatile bool Active;
        public static volatile int Cps = 10;
        public static volatile int DelayMs;
        public static volatile int ButtonIndex;
        public static volatile bool OverWindow;
        public static IntPtr WindowHandle;

        static readonly ManualResetEvent gate = new ManualResetEvent(false);
        static volatile bool quit;
        static Thread thread;

        public static void Start()
        {
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        public static void Shutdown() { quit = true; gate.Set(); }

        public static void SetActive(bool on)
        {
            Active = on;
            if (on) gate.Set(); else { gate.Reset(); OverWindow = false; }
        }

        static bool CursorOverWindow()
        {
            IntPtr h = WindowHandle;
            if (h == IntPtr.Zero || Native.IsIconic(h)) return false;
            Native.POINT p; Native.RECT r;
            if (!Native.GetCursorPos(out p) || !Native.GetWindowRect(h, out r)) return false;
            return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        }

        static void Loop()
        {
            Native.timeBeginPeriod(1);
            double freq = Stopwatch.Frequency;
            long start = 0, sent = 0;
            double lastPeriod = -1;
            bool wasActive = false;

            while (!quit)
            {
                if (!Active) { wasActive = false; gate.WaitOne(); continue; }

                long now = Stopwatch.GetTimestamp();
                double period = 1.0 / Cps + DelayMs / 1000.0;
                if (!wasActive || period != lastPeriod) { start = now; sent = 0; lastPeriod = period; wasActive = true; }

                long due = (long)(((now - start) / freq) / period) + 1;
                long n = due - sent;

                if (CursorOverWindow())
                {
                    OverWindow = true;
                    sent = due;
                    Thread.Sleep(10);
                    continue;
                }
                OverWindow = false;

                if (n > 0)
                {
                    if (n > 64) { sent = due - 64; n = 64; }
                    SendClicks((int)n);
                    sent += n;
                }

                double untilNext = (start + (sent) * period * freq - Stopwatch.GetTimestamp()) / freq;
                if (untilNext > 0.003) Thread.Sleep(1);
                else if (untilNext > 0) Thread.SpinWait(200);
                else Thread.Yield();
            }
            Native.timeEndPeriod(1);
        }

        static void SendClicks(int n)
        {
            uint down, up;
            switch (ButtonIndex)
            {
                case 1: down = 0x0008; up = 0x0010; break;
                case 2: down = 0x0020; up = 0x0040; break;
                default: down = 0x0002; up = 0x0004; break;
            }
            int size = Marshal.SizeOf(typeof(Native.INPUT));
            if (n == 1)
            {
                Native.INPUT[] d = new Native.INPUT[1], u = new Native.INPUT[1];
                d[0].mi.dwFlags = down; u[0].mi.dwFlags = up;
                Native.SendInput(1, d, size);
                long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 3000;
                while (Stopwatch.GetTimestamp() < end) { }
                Native.SendInput(1, u, size);
                return;
            }
            Native.INPUT[] inputs = new Native.INPUT[n * 2];
            for (int i = 0; i < n; i++)
            {
                inputs[2 * i].type = 0; inputs[2 * i].mi.dwFlags = down;
                inputs[2 * i + 1].type = 0; inputs[2 * i + 1].mi.dwFlags = up;
            }
            Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
        }
    }

    class MainForm : Form
    {
        TextBox hotkeyBox;
        Button clearBtn, startBtn, stopBtn, masterBtn;
        NumericUpDown cpsBox, delayBox;
        ComboBox buttonBox, presetBox;
        bool applyingPreset;
        Label statusLabel;
        System.Windows.Forms.Timer uiTimer;
        bool emergency;

        static string SettingsPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ARKworks AutoClicker");
                return Path.Combine(dir, "settings.txt");
            }
        }

        public MainForm()
        {
            Text = "ARK AutoClicker";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(310, 296);

            Label l1 = new Label(); l1.Text = "Hotkey (click box, then press key / mouse button):";
            l1.Location = new Point(12, 10); l1.AutoSize = true;

            hotkeyBox = new TextBox();
            hotkeyBox.ReadOnly = true; hotkeyBox.BackColor = SystemColors.Window;
            hotkeyBox.Location = new Point(12, 30); hotkeyBox.Size = new Size(220, 24);
            hotkeyBox.TextAlign = HorizontalAlignment.Center;
            hotkeyBox.Enter += delegate { BeginCapture(); };
            hotkeyBox.Leave += delegate { EndCapture(); };

            clearBtn = new Button(); clearBtn.Text = "Clear";
            clearBtn.Location = new Point(240, 29); clearBtn.Size = new Size(58, 26);
            clearBtn.Click += delegate { Hooks.Capturing = false; Hooks.Bound = null; ActiveControl = null; ShowHotkey(); };

            Label l2 = new Label(); l2.Text = "Clicks/sec (1-999):";
            l2.Location = new Point(12, 68); l2.AutoSize = true;

            cpsBox = new NumericUpDown();
            cpsBox.Minimum = 1; cpsBox.Maximum = 999; cpsBox.Value = 10;
            cpsBox.Location = new Point(112, 65); cpsBox.Size = new Size(56, 24);
            cpsBox.ValueChanged += delegate { Clicker.Cps = (int)cpsBox.Value; if (!applyingPreset) presetBox.SelectedIndex = 0; };
            cpsBox.TextChanged += delegate
            {
                int v;
                if (int.TryParse(cpsBox.Text, out v) && v >= 1 && v <= 999) Clicker.Cps = v;
            };

            Label l2b = new Label(); l2b.Text = "Delay (ms):";
            l2b.Location = new Point(176, 68); l2b.AutoSize = true;

            delayBox = new NumericUpDown();
            delayBox.Minimum = 0; delayBox.Maximum = 5000; delayBox.Value = 0;
            delayBox.Location = new Point(244, 65); delayBox.Size = new Size(54, 24);
            delayBox.ValueChanged += delegate { Clicker.DelayMs = (int)delayBox.Value; if (!applyingPreset) presetBox.SelectedIndex = 0; };
            delayBox.TextChanged += delegate
            {
                int v;
                if (int.TryParse(delayBox.Text, out v) && v >= 0 && v <= 5000) Clicker.DelayMs = v;
            };

            Label lp = new Label(); lp.Text = "Preset:";
            lp.Location = new Point(12, 102); lp.AutoSize = true;

            presetBox = new ComboBox(); presetBox.DropDownStyle = ComboBoxStyle.DropDownList;
            presetBox.Items.AddRange(new object[] { "Custom", "BedWars (150 CPS)" });
            presetBox.SelectedIndex = 0;
            presetBox.Location = new Point(112, 99); presetBox.Size = new Size(186, 24);
            presetBox.SelectedIndexChanged += delegate
            {
                if (applyingPreset || presetBox.SelectedIndex != 1) return;
                applyingPreset = true;
                cpsBox.Value = 150; delayBox.Value = 0;
                applyingPreset = false;
            };

            Label l3 = new Label(); l3.Text = "Mouse button to click:";
            l3.Location = new Point(12, 134); l3.AutoSize = true;

            buttonBox = new ComboBox(); buttonBox.DropDownStyle = ComboBoxStyle.DropDownList;
            buttonBox.Items.AddRange(new object[] { "Left", "Right", "Middle" });
            buttonBox.SelectedIndex = 0;
            buttonBox.Location = new Point(200, 131); buttonBox.Size = new Size(98, 24);
            buttonBox.SelectedIndexChanged += delegate { Clicker.ButtonIndex = buttonBox.SelectedIndex; };

            startBtn = new Button(); startBtn.Text = "Start";
            startBtn.Location = new Point(12, 164); startBtn.Size = new Size(140, 36);
            startBtn.Click += delegate { SetClicking(true); };

            stopBtn = new Button(); stopBtn.Text = "Stop";
            stopBtn.Location = new Point(158, 164); stopBtn.Size = new Size(140, 36);
            stopBtn.Click += delegate { SetClicking(false); };

            masterBtn = new Button();
            masterBtn.Location = new Point(12, 208); masterBtn.Size = new Size(286, 30);
            masterBtn.Click += delegate { SetMaster(!Hooks.MasterOn); };

            statusLabel = new Label();
            statusLabel.Location = new Point(12, 246); statusLabel.Size = new Size(286, 20);
            statusLabel.TextAlign = ContentAlignment.MiddleCenter;
            statusLabel.Font = new Font("Segoe UI", 9f, FontStyle.Bold);

            Label hint = new Label(); hint.Text = "Double-tap Esc = emergency shut-off.\r\nClicks are paused while the cursor is over this window.";
            hint.Location = new Point(12, 266); hint.Size = new Size(286, 30);
            hint.ForeColor = SystemColors.GrayText; hint.Font = new Font("Segoe UI", 7.5f);
            hint.TextAlign = ContentAlignment.TopCenter;

            Controls.AddRange(new Control[] { l1, hotkeyBox, clearBtn, l2, cpsBox, l2b, delayBox, lp, presetBox, l3, buttonBox, startBtn, stopBtn, masterBtn, statusLabel, hint });

            Hooks.OnCaptured = delegate (Hotkey h) { BeginInvoke((MethodInvoker)delegate { Hooks.Bound = h; ActiveControl = null; ShowHotkey(); }); };
            Hooks.OnCaptureCancelled = delegate { BeginInvoke((MethodInvoker)delegate { ActiveControl = null; ShowHotkey(); }); };
            Hooks.OnToggle = delegate { BeginInvoke((MethodInvoker)delegate { SetClicking(!Clicker.Active); }); };
            Hooks.OnEmergency = delegate { BeginInvoke((MethodInvoker)EmergencyStop); };

            uiTimer = new System.Windows.Forms.Timer(); uiTimer.Interval = 150;
            uiTimer.Tick += delegate { RefreshUi(); };
            uiTimer.Start();

            Deactivate += delegate { if (hotkeyBox.Focused) ActiveControl = null; };
            Shown += delegate { ActiveControl = null; };
            FormClosed += delegate { SaveSettings(); Clicker.SetActive(false); Clicker.Shutdown(); Hooks.Stop(); };

            LoadSettings();
            ShowHotkey();
            RefreshUi();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Clicker.WindowHandle = Handle;
        }

        void BeginCapture()
        {
            hotkeyBox.Text = "Press a key or mouse button...";
            Hooks.Capturing = true;
        }

        void EndCapture()
        {
            Hooks.Capturing = false;
            ShowHotkey();
        }

        void ShowHotkey()
        {
            Hotkey h = Hooks.Bound;
            hotkeyBox.Text = (h == null) ? "(none)" : h.ToString();
        }

        void SetClicking(bool on)
        {
            if (on && !Hooks.MasterOn) return;
            if (on) emergency = false;
            Clicker.SetActive(on);
            RefreshUi();
        }

        void SetMaster(bool on)
        {
            Hooks.MasterOn = on;
            if (!on) Clicker.SetActive(false); else emergency = false;
            RefreshUi();
        }

        void EmergencyStop()
        {
            emergency = true;
            Hooks.MasterOn = false;
            Clicker.SetActive(false);
            ActiveControl = null;
            ShowHotkey();
            RefreshUi();
        }

        void RefreshUi()
        {
            bool master = Hooks.MasterOn;
            bool active = Clicker.Active;

            masterBtn.Text = master ? "Master switch: ON  (click to turn everything OFF)" : "Master switch: OFF  (click to turn ON)";
            masterBtn.ForeColor = master ? Color.DarkGreen : Color.Firebrick;
            startBtn.Enabled = master && !active;
            stopBtn.Enabled = active;

            if (!master)
            {
                statusLabel.ForeColor = Color.Firebrick;
                statusLabel.Text = emergency ? "EMERGENCY STOP - turned OFF" : "OFF - hotkey and clicking disabled";
            }
            else if (active)
            {
                statusLabel.ForeColor = Color.DarkGreen;
                statusLabel.Text = Clicker.OverWindow ? "Paused (cursor over this window)" : "CLICKING at " + Clicker.Cps + "/sec" + (Clicker.DelayMs > 0 ? " +" + Clicker.DelayMs + "ms" : "");
            }
            else
            {
                statusLabel.ForeColor = SystemColors.ControlText;
                statusLabel.Text = "Idle";
            }
        }

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                int vk = 0, mouse = 0, mods = 0;
                foreach (string line in File.ReadAllLines(SettingsPath))
                {
                    string[] kv = line.Split('=');
                    if (kv.Length != 2) continue;
                    int v; if (!int.TryParse(kv[1], out v)) continue;
                    switch (kv[0])
                    {
                        case "cps": if (v >= 1 && v <= 999) cpsBox.Value = v; break;
                        case "delay": if (v >= 0 && v <= 5000) delayBox.Value = v; break;
                        case "button": if (v >= 0 && v <= 2) buttonBox.SelectedIndex = v; break;
                        case "vk": vk = v; break;
                        case "mouse": mouse = v; break;
                        case "mods": mods = v; break;
                    }
                }
                if (vk != 0 || mouse != 0) Hooks.Bound = new Hotkey(vk, mouse, mods);
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                Hotkey h = Hooks.Bound;
                File.WriteAllLines(SettingsPath, new string[] {
                    "cps=" + (int)cpsBox.Value,
                    "delay=" + (int)delayBox.Value,
                    "button=" + buttonBox.SelectedIndex,
                    "vk=" + (h == null ? 0 : h.Vk),
                    "mouse=" + (h == null ? 0 : h.Mouse),
                    "mods=" + (h == null ? 0 : h.Mods) });
            }
            catch { }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (Mutex m = new Mutex(true, "ARKworks.AutoClicker.SingleInstance", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Native.DisablePowerThrottling();
                Clicker.Start();
                Hooks.Start();
                Application.Run(new MainForm());
            }
        }
    }
}
