using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ToGif
{
    internal class Overlay : Form
    {
        protected Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(33, 34, 49);
            ForeColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 10f);
        }
    }

    internal sealed class Picker : Overlay
    {
        readonly Bitmap frozen;
        readonly Rectangle desktop;
        Point? start;
        Point mouse;
        public Rectangle Selection { get; private set; }
        public Picker()
        {
            desktop = SystemInformation.VirtualScreen;
            Bounds = desktop;
            frozen = new Bitmap(desktop.Width, desktop.Height);
            using (var g = Graphics.FromImage(frozen)) g.CopyFromScreen(desktop.Location, Point.Empty, desktop.Size);
            Cursor = Cursors.Cross;
            mouse = new Point(Cursor.Position.X - desktop.X, Cursor.Position.Y - desktop.Y);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = desktop;
            Activate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.DrawImageUnscaled(frozen, 0, 0);
            var box = Selection;
            if (!box.IsEmpty) g.SetClip(box, CombineMode.Exclude);
            using (var dim = new SolidBrush(Color.FromArgb(128, 14, 16, 33))) g.FillRectangle(dim, ClientRectangle);
            g.ResetClip();
            if (!box.IsEmpty)
            {
                using (var pen = new Pen(Color.FromArgb(255, 93, 105), 2)) g.DrawRectangle(pen, box);
            }
            string hint = !start.HasValue ? "拖动选择录制区域     ·     Esc 取消" :
                box.Width + " × " + box.Height + (box.Width < 16 || box.Height < 16 ? "    选区太小" : "    松开开始");
            Size size = TextRenderer.MeasureText(hint, Font);
            size.Width += 24; size.Height += 16;
            var bounds = Screen.FromPoint(Cursor.Position).Bounds;
            bounds.Offset(-desktop.X, -desktop.Y);
            int x = Math.Max(bounds.Left, Math.Min(bounds.Right - size.Width, mouse.X + 15));
            int y = mouse.Y + 20 + size.Height > bounds.Bottom ? mouse.Y - size.Height - 15 : mouse.Y + 20;
            var label = new Rectangle(new Point(x, y), size);
            using (var brush = new SolidBrush(BackColor)) g.FillRectangle(brush, label);
            TextRenderer.DrawText(g, hint, Font, label, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
            if (e.Button == MouseButtons.Left) { start = e.Location; Capture = true; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            if (start.HasValue)
            {
                var p = start.Value;
                Selection = Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(
                    Math.Min(p.X, mouse.X), Math.Min(p.Y, mouse.Y),
                    Math.Max(p.X, mouse.X), Math.Max(p.Y, mouse.Y)));
            }
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!start.HasValue || e.Button != MouseButtons.Left) return;
            OnMouseMove(e);
            Capture = false;
            start = null;
            if (Selection.Width < 16 || Selection.Height < 16) { Selection = Rectangle.Empty; Invalidate(); return; }
            var area = Selection;
            area.Offset(desktop.Location);
            Selection = area;
            DialogResult = DialogResult.OK;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) frozen?.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class Outline : Overlay
    {
        readonly Rectangle frame;
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000020; return cp; }
        }
        public Outline(Rectangle area)
        {
            frame = Rectangle.Inflate(area, 2, 2);
            BackColor = Color.FromArgb(255, 81, 100);
            Bounds = frame;
            var rim = new Region(new Rectangle(Point.Empty, frame.Size));
            rim.Exclude(new Rectangle(2, 2, area.Width, area.Height));
            Region = rim;
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Bounds = frame; }
    }

    internal sealed class ControlsBar : Overlay
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, int w, int l);
        readonly Label status;
        readonly Button pause, stop;
        public bool CanExclude { get; private set; }
        protected override bool ShowWithoutActivation => true;
        public ControlsBar(Rectangle area, Action onPause, Action onStop)
        {
            var screen = Screen.FromRectangle(area);
            var work = screen.WorkingArea;
            Location = work.Location;
            float scale = DeviceDpi / 96f;
            int D(int value) => (int)Math.Round(value * scale);
            Size = new Size(D(306), D(46));
            int x = Math.Max(work.Left, Math.Min(work.Right - Width, area.Right - Width));
            int y = area.Bottom + Height + D(8) <= work.Bottom ? area.Bottom + D(8) :
                area.Top - Height - D(8) >= work.Top ? area.Top - Height - D(8) : work.Top + D(12);
            Location = new Point(x, y);
            status = new Label { Bounds = new Rectangle(D(7), 0, D(125), Height),
                TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.SizeAll };
            status.MouseDown += (s,e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xa1, 2, 0); } };
            Controls.Add(status);
            Button Make(int left, int width, Color bg, string text, Action action)
            {
                var button = new Button { Bounds = new Rectangle(D(left), D(7), D(width), D(32)),
                    Text = text, BackColor = bg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, TabStop = false };
                button.FlatAppearance.BorderSize = 0;
                button.Click += (s,e) => action();
                Controls.Add(button);
                return button;
            }
            pause = Make(134, 66, Color.FromArgb(65, 67, 88), "暂停", onPause);
            stop = Make(207, 92, Color.FromArgb(227, 54, 76), "停止 F8", onStop);
            VisibleChanged += (s,e) =>
            {
                if (Visible) CanExclude = Environment.OSVersion.Version.Build >= 19041 && SetWindowDisplayAffinity(Handle, 0x11);
            };
            FormClosing += (s,e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; onStop(); } };
        }
        public void UpdateState(string text, bool counting, bool paused, bool hotkey)
        {
            status.Text = text;
            status.ForeColor = counting || paused ? Color.Gold : Color.White;
            pause.Enabled = !counting;
            pause.Text = paused ? "继续" : "暂停";
            stop.Text = (counting ? "取消" : "停止") + (hotkey ? " F8" : "");
        }
    }
}
