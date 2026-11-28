using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace FFTodo
{
    /// <summary>두 칸짜리 선택 버튼 (예: AM | PM). 선택된 칸만 은은하게 채워진다.</summary>
    public class SegmentToggle : Control
    {
        private readonly string[] items;
        private int selected;
        private int hover = -1;
        public event EventHandler SelectedChanged;

        public SegmentToggle(params string[] items)
        {
            this.items = items;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            Size = new Size(84, 23);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public int SelectedIndex
        {
            get => selected;
            set { if (value == selected || value < 0 || value >= items.Length) return; selected = value; Invalidate(); SelectedChanged?.Invoke(this, EventArgs.Empty); }
        }

        private Rectangle Seg(int i)
        {
            int w = (Width - 1) / items.Length;
            return new Rectangle(i * w, 0, i == items.Length - 1 ? Width - 1 - i * w : w, Height - 1);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? SystemColors.Control);
            var outer = new Rectangle(0, 0, Width - 1, Height - 1);
            bool en = Enabled;
            using (var path = Round(outer, 4))
            {
                using (var b = new SolidBrush(en ? Color.White : Color.FromArgb(245, 245, 245))) g.FillPath(b, path);
                // 선택 칸 채우기 (바깥 모서리 둥글게 유지하려고 클립)
                var clip = g.Clip; g.SetClip(path);
                var sr = Seg(selected);
                using (var b = new SolidBrush(en ? Color.FromArgb(222, 234, 250) : Color.FromArgb(230, 230, 230))) g.FillRectangle(b, sr);
                if (hover >= 0 && hover != selected && en)
                    using (var b = new SolidBrush(Color.FromArgb(242, 246, 252))) g.FillRectangle(b, Seg(hover));
                g.Clip = clip;
                using (var p = new Pen(Focused ? Color.FromArgb(120, 160, 215) : Color.FromArgb(185, 190, 198))) g.DrawPath(p, path);
            }
            for (int i = 1; i < items.Length; i++)
            {
                int x = Seg(i).X;
                using (var p = new Pen(Color.FromArgb(205, 210, 218))) g.DrawLine(p, x, 3, x, Height - 4);
            }
            for (int i = 0; i < items.Length; i++)
            {
                var c = !en ? Color.FromArgb(170, 170, 170) : i == selected ? Color.FromArgb(25, 90, 170) : Color.FromArgb(120, 125, 135);
                TextRenderer.DrawText(g, items[i], Font, Seg(i), c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath(); int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = -1; for (int i = 0; i < items.Length; i++) if (Seg(i).Contains(e.Location)) h = i;
            if (h != hover) { hover = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            for (int i = 0; i < items.Length; i++) if (Seg(i).Contains(e.Location)) SelectedIndex = i;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == System.Windows.Forms.Keys.Left) SelectedIndex = Math.Max(0, selected - 1);
            else if (e.KeyCode == System.Windows.Forms.Keys.Right) SelectedIndex = Math.Min(items.Length - 1, selected + 1);
            else if (e.KeyCode == System.Windows.Forms.Keys.Space) SelectedIndex = (selected + 1) % items.Length;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    }

    /// <summary>두 자리로 표시되는 숫자 입력 (05, 30 …)</summary>
    public class PadNumeric : NumericUpDown
    {
        protected override void UpdateEditText() { Text = ((int)Value).ToString("00"); }
    }

    /// <summary>12시간제 시각 입력: [AM|PM] [시] : [분]</summary>
    public class TimeInput : FlowLayoutPanel
    {
        private readonly SegmentToggle ampm = new SegmentToggle("AM", "PM");
        private readonly NumericUpDown hour = new NumericUpDown { Minimum = 1, Maximum = 12, Value = 9, Width = 44, TextAlign = HorizontalAlignment.Center };
        private readonly PadNumeric minute = new PadNumeric { Minimum = 0, Maximum = 59, Width = 48, TextAlign = HorizontalAlignment.Center };
        private bool guard;
        public event EventHandler ValueChanged;

        public TimeInput()
        {
            AutoSize = true; WrapContents = false; Margin = new Padding(0); Padding = new Padding(0);
            ampm.Margin = new Padding(0, 1, 8, 0);
            hour.Margin = new Padding(0);
            minute.Margin = new Padding(0);
            var colon = new Label { Text = ":", AutoSize = true, Margin = new Padding(2, 4, 2, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            Controls.AddRange(new Control[] { ampm, hour, colon, minute });
            ampm.SelectedChanged += (s, e) => Raise();
            hour.ValueChanged += (s, e) => Raise();
            minute.ValueChanged += (s, e) => Raise();
        }

        private void Raise() { if (!guard) ValueChanged?.Invoke(this, EventArgs.Empty); }

        /// <summary>하루 중 시각 (0:00 ~ 23:59)</summary>
        public TimeSpan Value
        {
            get
            {
                int h12 = (int)hour.Value % 12;           // 12 → 0
                int h = h12 + (ampm.SelectedIndex == 1 ? 12 : 0);
                return new TimeSpan(h, (int)minute.Value, 0);
            }
            set
            {
                guard = true;
                int h = ((value.Hours % 24) + 24) % 24;
                ampm.SelectedIndex = h >= 12 ? 1 : 0;
                hour.Value = h % 12 == 0 ? 12 : h % 12;
                minute.Value = value.Minutes;
                guard = false;
            }
        }

        public static string Format12(TimeSpan t)
        {
            int h = ((t.Hours % 24) + 24) % 24;
            return (h >= 12 ? "PM " : "AM ") + (h % 12 == 0 ? 12 : h % 12) + ":" + t.Minutes.ToString("00");
        }
    }
}
