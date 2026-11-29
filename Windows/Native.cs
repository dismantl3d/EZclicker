using System;
using System.Runtime.InteropServices;

namespace ARKworks
{
    static class Native
    {
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        public static IntPtr MainWindow;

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
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public INPUTUNION u; }

        public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
        public const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;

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
        public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("winmm.dll")]
        public static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")]
        public static extern uint timeEndPeriod(uint ms);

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

        public static int InputSize { get { return Marshal.SizeOf(typeof(INPUT)); } }

        public static bool ForegroundIsMain()
        {
            return MainWindow != IntPtr.Zero && GetForegroundWindow() == MainWindow;
        }

        public static bool PointInWindow(IntPtr h, int x, int y)
        {
            if (h == IntPtr.Zero || IsIconic(h)) return false;
            RECT r;
            if (!GetWindowRect(h, out r)) return false;
            return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
        }

        public static bool CursorInMainWindow()
        {
            POINT p;
            if (!GetCursorPos(out p)) return false;
            return PointInWindow(MainWindow, p.X, p.Y);
        }

        static bool IsExtended(int vk)
        {
            return (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x6F || vk == 0x90
                || vk == 0xA3 || vk == 0xA5 || vk == 0x5B || vk == 0x5C;
        }

        public static void SendKey(int vk, bool down)
        {
            uint scan = MapVirtualKey((uint)vk, 0);
            INPUT[] a = new INPUT[1];
            a[0].type = 1;
            if (scan != 0)
            {
                uint flags = 0x0008;
                if (IsExtended(vk)) flags |= 0x0001;
                if (!down) flags |= 0x0002;
                a[0].u.ki.wScan = (ushort)scan;
                a[0].u.ki.dwFlags = flags;
            }
            else
            {
                a[0].u.ki.wVk = (ushort)vk;
                a[0].u.ki.dwFlags = down ? 0u : 0x0002u;
            }
            SendInput(1, a, InputSize);
        }

        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);

        static void ToAbs(int x, int y, out int ax, out int ay)
        {
            int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77);
            int vw = Math.Max(2, GetSystemMetrics(78)), vh = Math.Max(2, GetSystemMetrics(79));
            ax = (int)(((long)(x - vx) * 65535 + (vw - 1) / 2) / (vw - 1));
            ay = (int)(((long)(y - vy) * 65535 + (vh - 1) / 2) / (vh - 1));
        }

        public static void CursorAbs(out int ax, out int ay)
        {
            POINT p;
            ax = 0; ay = 0;
            if (!GetCursorPos(out p)) return;
            ToAbs(p.X, p.Y, out ax, out ay);
        }

        static bool jHave;
        static int jBaseX, jBaseY, jTX, jTY;

        public static void NextJitter(out int ax, out int ay)
        {
            POINT p;
            ax = 0; ay = 0;
            if (!GetCursorPos(out p)) return;
            int right = GetSystemMetrics(76) + GetSystemMetrics(78) - 1;
            if (!(jHave && Math.Abs(p.X - jTX) <= 2 && Math.Abs(p.Y - jTY) <= 2))
            {
                jBaseX = p.X; jBaseY = p.Y;
                jTX = p.X + 1 > right ? p.X - 1 : p.X + 1;
            }
            else if (jTX == jBaseX)
            {
                jTX = jBaseX + 1 > right ? jBaseX - 1 : jBaseX + 1;
            }
            else
            {
                jTX = jBaseX;
            }
            jTY = jBaseY;
            jHave = true;
            ToAbs(jTX, jTY, out ax, out ay);
        }

        public static void SendMouseMoveDown(int btn)
        {
            int ax, ay;
            NextJitter(out ax, out ay);
            INPUT[] a = new INPUT[2];
            a[0].type = 0; a[0].u.mi.dx = ax; a[0].u.mi.dy = ay; a[0].u.mi.dwFlags = 0xC001u;
            a[1].type = 0; a[1].u.mi.dx = ax; a[1].u.mi.dy = ay;
            a[1].u.mi.dwFlags = DownFlag(btn) | 0xC001u;
            SendInput(2, a, InputSize);
        }

        public static void SendMouseUpOnly(int btn)
        {
            INPUT[] a = new INPUT[1];
            a[0].type = 0;
            a[0].u.mi.dwFlags = btn == 2 ? 0x0010u : (btn == 3 ? 0x0040u : 0x0004u);
            SendInput(1, a, InputSize);
        }

        public static uint DownFlag(int btn)
        {
            return btn == 2 ? 0x0008u : (btn == 3 ? 0x0020u : 0x0002u);
        }

        public static void SendMouse(int btn, bool down)
        {
            INPUT[] a = new INPUT[1];
            a[0].type = 0;
            int ax, ay;
            CursorAbs(out ax, out ay);
            a[0].u.mi.dx = ax; a[0].u.mi.dy = ay;
            uint flags;
            switch (btn)
            {
                case 1: flags = down ? 0x0002u : 0x0004u; break;
                case 2: flags = down ? 0x0008u : 0x0010u; break;
                case 3: flags = down ? 0x0020u : 0x0040u; break;
                case 4: flags = down ? 0x0080u : 0x0100u; a[0].u.mi.mouseData = 1; break;
                default: flags = down ? 0x0080u : 0x0100u; a[0].u.mi.mouseData = 2; break;
            }
            a[0].u.mi.dwFlags = flags | 0xC001u;
            SendInput(1, a, InputSize);
        }
    }
}
