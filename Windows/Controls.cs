using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ARKworks
{
    sealed class CaptureBox : TextBox
    {
        public Hotkey Value;
        readonly int mode;
        public event EventHandler ValueChanged;

        public CaptureBox(int mode)
        {
            this.mode = mode;
            ReadOnly = true;
            BackColor = SystemColors.Window;
            TextAlign = HorizontalAlignment.Center;
            TabStop = false;
            ShowValue();
        }

        public void SetValue(Hotkey h) { Value = h; ShowValue(); }

        void ShowValue() { Text = Value == null ? "(none)" : Value.ToString(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            Hooks.OnCaptured = Captured;
            Hooks.OnCaptureCancelled = Cancelled;
            Text = mode == 2 ? "Press a key..." : "Press a key or mouse button...";
            Hooks.CaptureMode = mode;
        }

        protected override void OnLeave(EventArgs e)
        {
            base.OnLeave(e);
            Hooks.CaptureMode = 0;
            ShowValue();
        }

        void Release()
        {
            Form f = FindForm();
            if (f != null) f.ActiveControl = null;
        }

        void Captured(Hotkey h)
        {
            if (!IsHandleCreated) return;
            BeginInvoke((MethodInvoker)delegate
            {
                Value = h;
                ShowValue();
                Release();
                EventHandler c = ValueChanged;
                if (c != null) c(this, EventArgs.Empty);
            });
        }

        void Cancelled()
        {
            if (!IsHandleCreated) return;
            BeginInvoke((MethodInvoker)delegate { ShowValue(); Release(); });
        }
    }

    sealed class MacroListControl : Control
    {
        public const int RowH = 38;
        public List<Macro> Items = new List<Macro>();
        public string RunningId;
        public event Action<Macro> PlayClicked;
        public event Action<Macro> EditClicked;
        public event Action<Macro> DeleteClicked;

        int hoverRow = -1, hoverIcon = -1;
        readonly ToolTip tip = new ToolTip();
        static readonly Color Green = Color.FromArgb(40, 160, 70);
        static readonly Color Red = Color.FromArgb(205, 50, 50);

        public MacroListControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SystemColors.Window;
        }

        public void Reload()
        {
            Height = Math.Max(Items.Count * RowH, 1);
            Invalidate();
        }

        Rectangle IconRect(int row, int icon)
        {
            const int size = 24, gap = 4;
            int startX = Width - 8 - (3 * size + 2 * gap);
            return new Rectangle(startX + icon * (size + gap), row * RowH + (RowH - size) / 2, size, size);
        }

        int IconAt(int row, Point p)
        {
            for (int i = 0; i < 3; i++) if (IconRect(row, i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int row = e.Y / RowH;
            if (row >= Items.Count) row = -1;
            int icon = row >= 0 ? IconAt(row, e.Location) : -1;
            if (row != hoverRow || icon != hoverIcon)
            {
                hoverRow = row;
                if (icon != hoverIcon)
                {
                    string t = "";
                    if (icon == 0) t = (row >= 0 && Items[row].Id == RunningId) ? "Stop" : "Start";
                    else if (icon == 1) t = "Edit";
                    else if (icon == 2) t = "Delete";
                    tip.SetToolTip(this, t);
                }
                hoverIcon = icon;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverRow = -1; hoverIcon = -1;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            int row = e.Y / RowH;
            if (row < 0 || row >= Items.Count) return;
            int icon = IconAt(row, e.Location);
            Macro m = Items[row];
            if (icon == 0 && PlayClicked != null) PlayClicked(m);
            else if (icon == 1 && EditClicked != null) EditClicked(m);
            else if (icon == 2 && DeleteClicked != null) DeleteClicked(m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            if (Items.Count == 0) return;

            using (Font nameFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (Font subFont = new Font("Segoe UI", 8f))
            using (Pen sep = new Pen(Color.FromArgb(225, 225, 225)))
            {
                for (int i = 0; i < Items.Count; i++)
                {
                    Macro m = Items[i];
                    int y = i * RowH;
                    bool running = (m.Id == RunningId);
                    if (i == hoverRow)
                        using (Brush b = new SolidBrush(Color.FromArgb(236, 243, 252))) g.FillRectangle(b, 0, y, Width, RowH);
                    if (running)
                        using (Brush b = new SolidBrush(Green)) g.FillRectangle(b, 0, y, 4, RowH);

                    g.DrawString(m.Name, nameFont, SystemBrushes.ControlText, 12, y + 4);
                    string sub = (m.Key == null ? "no hotkey" : m.Key.ToString()) + "  -  " + Store.Describe(m.Events).Count + " actions";
                    g.DrawString(sub, subFont, SystemBrushes.GrayText, 12, y + 21);
                    g.DrawLine(sep, 0, y + RowH - 1, Width, y + RowH - 1);

                    if (i == hoverRow)
                    {
                        for (int k = 0; k < 3; k++)
                        {
                            Rectangle r = IconRect(i, k);
                            if (k == hoverIcon)
                                using (Brush b = new SolidBrush(Color.FromArgb(210, 224, 245))) g.FillEllipse(b, r);
                            DrawIcon(g, k, r, running);
                        }
                    }
                }
            }
        }

        static void DrawIcon(Graphics g, int icon, Rectangle r, bool running)
        {
            if (icon == 0)
            {
                if (running)
                    using (Brush b = new SolidBrush(Red)) g.FillRectangle(b, r.X + 7, r.Y + 7, 10, 10);
                else
                    using (Brush b = new SolidBrush(Green))
                        g.FillPolygon(b, new Point[] { new Point(r.X + 8, r.Y + 5), new Point(r.X + 8, r.Y + 19), new Point(r.X + 19, r.Y + 12) });
            }
            else if (icon == 1)
            {
                using (Pen p = new Pen(Color.FromArgb(70, 70, 70), 3f))
                    g.DrawLine(p, r.X + 8, r.Y + 16, r.X + 17, r.Y + 7);
                using (Brush b = new SolidBrush(Color.FromArgb(70, 70, 70)))
                    g.FillPolygon(b, new Point[] { new Point(r.X + 6, r.Y + 19), new Point(r.X + 6, r.Y + 15), new Point(r.X + 10, r.Y + 18) });
            }
            else
            {
                using (Pen p = new Pen(Red, 2f))
                {
                    g.DrawLine(p, r.X + 6, r.Y + 8, r.X + 18, r.Y + 8);
                    g.DrawRectangle(p, r.X + 10, r.Y + 5, 4, 3);
                    g.DrawRectangle(p, r.X + 8, r.Y + 8, 8, 11);
                }
            }
        }
    }
}
