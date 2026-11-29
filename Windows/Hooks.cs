using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ARKworks
{
    static class Hooks
    {
        static Native.HookProc kbProc = KbCallback;
        static Native.HookProc msProc = MsCallback;
        static IntPtr kbHook, msHook;

        public static volatile Binding[] Bindings = new Binding[0];
        public static volatile int CaptureMode;
        public static volatile bool MasterOn = true;
        public static volatile bool Recording;

        public static Action<Hotkey> OnCaptured;
        public static Action OnCaptureCancelled;
        public static Action<string> OnHotkey;
        public static Action OnEmergency;
        public static Action OnRecordStop;

        static readonly bool[] keyDown = new bool[256];
        static readonly bool[] keySwallowed = new bool[256];
        static readonly bool[] msSwallowed = new bool[6];
        static long lastEsc;

        static readonly object recLock = new object();
        static List<MacroEvent> recEvents = new List<MacroEvent>();
        static long recT0;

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

        public static void BeginRecording()
        {
            lock (recLock)
            {
                recEvents = new List<MacroEvent>();
                recT0 = Stopwatch.GetTimestamp();
            }
            Recording = true;
        }

        public static List<MacroEvent> EndRecording()
        {
            Recording = false;
            List<MacroEvent> result;
            lock (recLock)
            {
                result = recEvents;
                recEvents = new List<MacroEvent>();
            }
            while (result.Count > 0 && result[result.Count - 1].Kind < 2 && result[result.Count - 1].Code == 0x1B)
                result.RemoveAt(result.Count - 1);
            if (result.Count > 0)
            {
                long first = result[0].T;
                foreach (MacroEvent e in result) e.T -= first;
            }
            return result;
        }

        static long RecNow()
        {
            return (Stopwatch.GetTimestamp() - recT0) * 1000 / Stopwatch.Frequency;
        }

        static void RecordKey(int vk, bool down)
        {
            if (Native.ForegroundIsMain()) return;
            MacroEvent e = new MacroEvent();
            e.Kind = down ? 0 : 1;
            e.Code = vk;
            lock (recLock) { e.T = RecNow(); recEvents.Add(e); }
        }

        static void RecordMouse(int btn, bool down, int x, int y)
        {
            if (Native.PointInWindow(Native.MainWindow, x, y)) return;
            MacroEvent e = new MacroEvent();
            e.Kind = down ? 2 : 3;
            e.Code = btn;
            e.X = x; e.Y = y;
            lock (recLock) { e.T = RecNow(); recEvents.Add(e); }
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
                        if (Recording) RecordKey(vk, false);
                        if (keySwallowed[vk]) { keySwallowed[vk] = false; return (IntPtr)1; }
                    }
                    else if (down)
                    {
                        bool repeat = keyDown[vk];
                        keyDown[vk] = true;
                        if (Recording && !repeat) RecordKey(vk, true);

                        if (vk == 0x1B && !repeat)
                        {
                            long now = Environment.TickCount;
                            if (lastEsc != 0 && now - lastEsc <= 500)
                            {
                                lastEsc = 0;
                                CaptureMode = 0;
                                if (Recording)
                                {
                                    Recording = false;
                                    Action r = OnRecordStop; if (r != null) r();
                                }
                                else
                                {
                                    Action a = OnEmergency; if (a != null) a();
                                }
                            }
                            else lastEsc = now;
                        }

                        if (!Recording)
                        {
                            int mode = CaptureMode;
                            if (mode != 0)
                            {
                                keySwallowed[vk] = true;
                                if (!repeat)
                                {
                                    if (vk == 0x1B)
                                    {
                                        CaptureMode = 0;
                                        Action c = OnCaptureCancelled; if (c != null) c();
                                    }
                                    else if (!IsModifierKey(vk))
                                    {
                                        CaptureMode = 0;
                                        Action<Hotkey> cb = OnCaptured;
                                        if (cb != null) cb(new Hotkey(vk, 0, mode == 1 ? CurrentMods() : 0));
                                    }
                                }
                                return (IntPtr)1;
                            }

                            if (MasterOn)
                            {
                                int mods = CurrentMods();
                                Binding[] bs = Bindings;
                                for (int i = 0; i < bs.Length; i++)
                                {
                                    Hotkey h = bs[i].Key;
                                    if (h.Mouse == 0 && h.Vk == vk && h.Mods == mods)
                                    {
                                        keySwallowed[vk] = true;
                                        if (!repeat) { Action<string> t = OnHotkey; if (t != null) t(bs[i].Id); }
                                        return (IntPtr)1;
                                    }
                                }
                            }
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
                int btn = 0;
                bool down = false;
                switch (msg)
                {
                    case 0x201: btn = 1; down = true; break;
                    case 0x202: btn = 1; break;
                    case 0x204: btn = 2; down = true; break;
                    case 0x205: btn = 2; break;
                    case 0x207: btn = 3; down = true; break;
                    case 0x208: btn = 3; break;
                    case 0x20B: btn = 0; down = true; break;
                    case 0x20C: btn = 0; break;
                }
                bool isX = (msg == 0x20B || msg == 0x20C);

                if (btn != 0 || isX)
                {
                    Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    if (isX) btn = (((m.mouseData >> 16) & 0xFFFF) == 1) ? 4 : 5;

                    if ((m.flags & 1) == 0)
                    {
                        if (Recording)
                        {
                            RecordMouse(btn, down, m.pt.X, m.pt.Y);
                        }
                        else if (btn >= 3)
                        {
                            if (!down)
                            {
                                if (msSwallowed[btn]) { msSwallowed[btn] = false; return (IntPtr)1; }
                            }
                            else if (CaptureMode == 1)
                            {
                                CaptureMode = 0;
                                msSwallowed[btn] = true;
                                Action<Hotkey> cb = OnCaptured;
                                if (cb != null) cb(new Hotkey(0, btn, CurrentMods()));
                                return (IntPtr)1;
                            }
                            else if (CaptureMode == 0 && MasterOn)
                            {
                                int mods = CurrentMods();
                                Binding[] bs = Bindings;
                                for (int i = 0; i < bs.Length; i++)
                                {
                                    Hotkey h = bs[i].Key;
                                    if (h.Mouse == btn && h.Mods == mods)
                                    {
                                        msSwallowed[btn] = true;
                                        Action<string> t = OnHotkey; if (t != null) t(bs[i].Id);
                                        return (IntPtr)1;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
        }
    }
}
