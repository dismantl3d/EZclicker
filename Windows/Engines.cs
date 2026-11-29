using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ARKworks
{
    static class Timing
    {
        static readonly double F = Stopwatch.Frequency;
        public static double Now() { return Stopwatch.GetTimestamp() / F; }
    }

    sealed class Session
    {
        public volatile bool Init;
        public volatile bool StopRequested;
        public volatile int Phase;
        public double StartAt;
        public double EndAt;
        public long Count;

        public void Reset()
        {
            Init = false;
            StopRequested = false;
            Phase = 0;
            EndAt = 0;
        }

        public int Poll(double now, int startDelayMs, int endDelayMs, int limitMode, long limitValue)
        {
            if (!Init)
            {
                Init = true;
                StartAt = now + startDelayMs / 1000.0;
                EndAt = 0;
                Count = 0;
            }
            if (now < StartAt)
            {
                if (StopRequested) return 2;
                Phase = 1;
                return 1;
            }
            if (EndAt == 0)
            {
                bool limit = (limitMode == 1 && Count >= limitValue) || (limitMode == 2 && now - StartAt >= limitValue);
                if (limit || StopRequested) EndAt = now + endDelayMs / 1000.0;
            }
            if (EndAt != 0)
            {
                Phase = 2;
                return now >= EndAt ? 2 : 0;
            }
            Phase = 0;
            return 0;
        }

        public double Remaining()
        {
            double now = Timing.Now();
            if (Phase == 1) return Math.Max(0, StartAt - now);
            if (Phase == 2) return Math.Max(0, EndAt - now);
            return 0;
        }
    }

    static class Clicker
    {
        public static volatile bool Active;
        public static volatile int Cps = 10;
        public static volatile int ButtonIndex;
        public static volatile bool OverWindow;
        public static volatile int StartDelayMs;
        public static volatile int EndDelayMs;
        public static volatile int LimitMode;
        public static long LimitValue = 100;
        public static double Actual;

        static readonly Session session = new Session();
        static readonly ManualResetEvent gate = new ManualResetEvent(false);
        static volatile bool quit;

        public static int Phase { get { return session.Phase; } }
        public static double Remaining { get { return session.Remaining(); } }

        public static void Start()
        {
            Thread t = new Thread(Loop);
            t.IsBackground = true;
            t.Priority = ThreadPriority.AboveNormal;
            t.Start();
        }

        public static void Shutdown() { quit = true; gate.Set(); }

        public static void SetActive(bool on)
        {
            if (on) session.Reset();
            Active = on;
            if (on) gate.Set(); else { gate.Reset(); OverWindow = false; session.Phase = 0; }
        }

        public static void RequestStop()
        {
            if (!Active) return;
            if (session.Phase == 1 || session.StopRequested || EndDelayMs <= 0) { SetActive(false); return; }
            session.StopRequested = true;
        }

        static void Finish()
        {
            Active = false;
            gate.Reset();
            OverWindow = false;
            session.Phase = 0;
        }

        static void Loop()
        {
            Native.timeBeginPeriod(1);
            double start = 0;
            long sent = 0;
            double lastPeriod = -1;
            bool wasActive = false;
            double rateStart = 0;
            long rateCount = 0;

            while (!quit)
            {
                if (!Active) { wasActive = false; Actual = 0; gate.WaitOne(); continue; }

                double now = Timing.Now();
                int s = session.Poll(now, StartDelayMs, EndDelayMs, LimitMode, LimitValue);
                if (s == 2) { Finish(); continue; }
                if (s == 1) { wasActive = false; OverWindow = false; Thread.Sleep(2); continue; }

                double period = 1.0 / Math.Max(1, Cps);
                if (!wasActive || period != lastPeriod)
                {
                    start = now; sent = 0; lastPeriod = period; wasActive = true;
                    rateStart = now; rateCount = 0; Actual = 0;
                }

                long due = (long)((now - start) / period) + 1;
                long n = due - sent;

                if (Native.CursorInMainWindow())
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
                    if (session.EndAt == 0 && LimitMode == 1)
                    {
                        long remain = LimitValue - session.Count;
                        if (n > remain) n = remain;
                    }
                    if (n > 0)
                    {
                        double slack = start + (sent + 1) * period - Timing.Now();
                        SendClicks((int)n, slack);
                        sent += n;
                        session.Count += n;
                        rateCount += n;
                    }
                }

                double after = Timing.Now();
                if (after - rateStart >= 1.0)
                {
                    Actual = rateCount / (after - rateStart);
                    rateStart = after;
                    rateCount = 0;
                }

                double untilNext = start + sent * period - Timing.Now();
                if (untilNext > 0.003) Thread.Sleep(1);
                else if (untilNext > 0) Thread.SpinWait(200);
                else Thread.Yield();
            }
            Native.timeEndPeriod(1);
        }

        static void SendClicks(int n, double slack)
        {
            int btn = ButtonIndex == 1 ? 2 : (ButtonIndex == 2 ? 3 : 1);
            if (n == 1 && slack > 0.0004)
            {
                Native.SendMouse(btn, true);
                double end = Timing.Now() + Math.Min(0.001, slack * 0.3);
                while (Timing.Now() < end) { }
                Native.SendMouse(btn, false);
                return;
            }
            uint down, up;
            switch (btn)
            {
                case 2: down = 0x0008; up = 0x0010; break;
                case 3: down = 0x0020; up = 0x0040; break;
                default: down = 0x0002; up = 0x0004; break;
            }
            int ax, ay;
            Native.CursorAbs(out ax, out ay);
            Native.INPUT[] pair = new Native.INPUT[2];
            pair[0].type = 0; pair[0].u.mi.dwFlags = down | 0xC001u;
            pair[1].type = 0; pair[1].u.mi.dwFlags = up | 0xC001u;
            pair[0].u.mi.dx = ax; pair[0].u.mi.dy = ay;
            pair[1].u.mi.dx = ax; pair[1].u.mi.dy = ay;
            for (int i = 0; i < n; i++) Native.SendInput(2, pair, Native.InputSize);
        }
    }

    static class KeyEngine
    {
        public static volatile bool Active;
        public static volatile bool Paused;
        public static volatile int Vk;
        public static volatile int Mode;
        public static volatile int Cps = 10;
        public static volatile int DownMs = 20;
        public static volatile int HoldMs = 1000;
        public static volatile int PauseMs = 100;
        public static volatile int StartDelayMs;
        public static volatile int EndDelayMs;
        public static volatile int LimitMode;
        public static long LimitValue = 100;
        public static double Actual;
        public static Action OnFinished;

        static readonly Session session = new Session();
        static readonly ManualResetEvent gate = new ManualResetEvent(false);
        static volatile bool quit;
        static volatile int held;
        static double rateStart;
        static long rateCount;

        public static int Phase { get { return session.Phase; } }
        public static double Remaining { get { return session.Remaining(); } }

        public static void Start()
        {
            Thread t = new Thread(Loop);
            t.IsBackground = true;
            t.Priority = ThreadPriority.AboveNormal;
            t.Start();
        }

        public static void Shutdown()
        {
            quit = true;
            Active = false;
            gate.Set();
            int h = held;
            if (h != 0) { Native.SendKey(h, false); held = 0; }
        }

        public static void SetActive(bool on)
        {
            if (on) { session.Reset(); Actual = 0; rateStart = 0; rateCount = 0; }
            Active = on;
            if (on) gate.Set(); else { gate.Reset(); Paused = false; session.Phase = 0; }
        }

        public static void RequestStop()
        {
            if (!Active) return;
            if (session.Phase == 1 || session.StopRequested || EndDelayMs <= 0) { SetActive(false); return; }
            session.StopRequested = true;
        }

        static void Finish()
        {
            Active = false;
            gate.Reset();
            Paused = false;
            session.Phase = 0;
            Action f = OnFinished;
            if (f != null) f();
        }

        static void Down(int vk) { held = vk; Native.SendKey(vk, true); }
        static void Up(int vk) { Native.SendKey(vk, false); held = 0; }

        static int PollSession()
        {
            return session.Poll(Timing.Now(), StartDelayMs, EndDelayMs, LimitMode, LimitValue);
        }

        static bool WaitUntil(double target)
        {
            while (true)
            {
                if (!Active || quit) return false;
                if (Native.ForegroundIsMain()) return false;
                if (PollSession() == 2) { Finish(); return false; }
                double r = target - Timing.Now();
                if (r <= 0) return true;
                if (r > 0.003) Thread.Sleep(1); else Thread.SpinWait(100);
            }
        }

        static void Loop()
        {
            Native.timeBeginPeriod(1);
            while (!quit)
            {
                if (!Active) { gate.WaitOne(); continue; }
                if (Native.ForegroundIsMain())
                {
                    Paused = true;
                    if (PollSession() == 2) { Finish(); continue; }
                    Thread.Sleep(20);
                    continue;
                }
                Paused = false;
                int vk = Vk;
                if (vk == 0) { Finish(); continue; }
                if (Mode == 0) RunClick(vk); else RunHold(vk);
            }
            Native.timeEndPeriod(1);
        }

        static void RunClick(int vk)
        {
            double period = -1, start = 0;
            long k = 0;
            while (Active && !quit)
            {
                int s = PollSession();
                if (s == 2) { Finish(); return; }
                if (s == 1) { period = -1; Thread.Sleep(2); if (Native.ForegroundIsMain()) return; continue; }

                double p = 1.0 / Math.Max(1, Cps);
                if (p != period) { period = p; start = Timing.Now(); k = 0; }
                if (!WaitUntil(start + k * period)) return;
                if (session.EndAt == 0 && LimitMode == 1 && session.Count >= LimitValue) continue;

                Down(vk);
                double holdSec = Math.Min(DownMs / 1000.0, period * 0.5);
                bool ok = true;
                if (holdSec > 0) ok = WaitUntil(Timing.Now() + holdSec);
                Up(vk);
                session.Count++;
                double t = Timing.Now();
                if (rateStart == 0) rateStart = t;
                rateCount++;
                if (t - rateStart >= 1.0) { Actual = rateCount / (t - rateStart); rateStart = t; rateCount = 0; }
                if (!ok) return;
                k++;
            }
        }

        static void RunHold(int vk)
        {
            while (Active && !quit)
            {
                int s = PollSession();
                if (s == 2) { Finish(); return; }
                if (s == 1) { Thread.Sleep(2); if (Native.ForegroundIsMain()) return; continue; }

                Down(vk);
                int hold = HoldMs;
                bool ok = WaitUntil(Timing.Now() + (hold <= 0 ? 1e9 : hold / 1000.0));
                Up(vk);
                session.Count++;
                if (!ok) return;
                int pause = PauseMs;
                if (pause > 0 && !WaitUntil(Timing.Now() + pause / 1000.0)) return;
            }
        }
    }

    static class MacroPlayer
    {
        public static volatile bool Running;
        public static volatile bool Waiting;
        public static volatile string CurrentId;
        public static Action OnFinished;

        static volatile bool stop;

        public static void Play(Macro source)
        {
            if (Running) return;
            Macro m = source.Clone();
            Running = true;
            Waiting = false;
            stop = false;
            CurrentId = m.Id;
            Thread t = new Thread(delegate () { Run(m); });
            t.IsBackground = true;
            t.Priority = ThreadPriority.AboveNormal;
            t.Start();
        }

        public static void Stop() { stop = true; }

        static bool Until(double target)
        {
            while (true)
            {
                if (stop) return false;
                double r = target - Timing.Now();
                if (r <= 0) return true;
                if (r > 0.003) Thread.Sleep(1); else Thread.SpinWait(100);
            }
        }

        static void Run(Macro m)
        {
            HashSet<int> heldKeys = new HashSet<int>();
            HashSet<int> heldBtns = new HashSet<int>();
            HashSet<int> blockedKeys = new HashSet<int>();
            HashSet<int> blockedBtns = new HashSet<int>();
            Native.timeBeginPeriod(1);
            try
            {
                Waiting = true;
                while (!stop && Native.ForegroundIsMain()) Thread.Sleep(20);
                Waiting = false;

                int loops = 0;
                while (!stop)
                {
                    double t0 = Timing.Now();
                    double scale = 100.0 / Math.Max(10, m.SpeedPct);
                    foreach (MacroEvent e in m.Events)
                    {
                        if (!Until(t0 + e.T / 1000.0 * scale)) break;
                        Exec(m, e, heldKeys, heldBtns, blockedKeys, blockedBtns);
                    }
                    loops++;
                    if (m.Repeat != 0 && loops >= m.Repeat) break;
                    if (m.Events.Count == 0) break;
                }
            }
            finally
            {
                foreach (int k in heldKeys) Native.SendKey(k, false);
                foreach (int b in heldBtns) Native.SendMouse(b, false);
                Native.timeEndPeriod(1);
                Running = false;
                Waiting = false;
                CurrentId = null;
                Action f = OnFinished;
                if (f != null) f();
            }
        }

        static void Exec(Macro m, MacroEvent e, HashSet<int> heldKeys, HashSet<int> heldBtns, HashSet<int> blockedKeys, HashSet<int> blockedBtns)
        {
            if (e.Kind == 0)
            {
                if (Native.ForegroundIsMain()) { blockedKeys.Add(e.Code); return; }
                Native.SendKey(e.Code, true);
                heldKeys.Add(e.Code);
            }
            else if (e.Kind == 1)
            {
                if (blockedKeys.Remove(e.Code)) return;
                Native.SendKey(e.Code, false);
                heldKeys.Remove(e.Code);
            }
            else
            {
                if (m.UsePos) Native.SetCursorPos(e.X, e.Y);
                if (e.Kind == 2)
                {
                    if (Native.CursorInMainWindow()) { blockedBtns.Add(e.Code); return; }
                    Native.SendMouse(e.Code, true);
                    heldBtns.Add(e.Code);
                }
                else
                {
                    if (blockedBtns.Remove(e.Code)) return;
                    Native.SendMouse(e.Code, false);
                    heldBtns.Remove(e.Code);
                }
            }
        }
    }
}
