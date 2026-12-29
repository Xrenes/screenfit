using System;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace ScreenFit
{
    /// See-through overlay on one screen: drag a box over the black area.
    class MarkForm : Form
    {
        public int ResultEdge = Edge.Bottom, ResultPx;

        readonly double cmPerPx;
        readonly Font big = new Font("Segoe UI", 22f, FontStyle.Bold);
        readonly Font small = new Font("Segoe UI", 13f);
        Point start;
        Rectangle box;
        bool dragging;

        public MarkForm(MonitorInfo screen, double cmPerPx)
        {
            this.cmPerPx = cmPerPx;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = screen.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            BackColor = Color.Black;
            Opacity = 0.62;
            Cursor = Cursors.Cross;
            Text = "ScreenFit - mark the black area";

            var cancel = new Button { Text = "Cancel  (Esc)", Font = small, AutoSize = true, BackColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Default };
            cancel.Click += (s, e) => Close();
            Controls.Add(cancel);
            Load += (s, e) => cancel.Location = new Point((ClientSize.Width - cancel.Width) / 2, ClientSize.Height / 2 + 10);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Close(); return; }
            dragging = true;
            start = Clamp(e.Location);
            box = new Rectangle(start, Size.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            var p = Clamp(e.Location);
            box = Rectangle.FromLTRB(Math.Min(start.X, p.X), Math.Min(start.Y, p.Y), Math.Max(start.X, p.X), Math.Max(start.Y, p.Y));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            if (box.Width < 4 && box.Height < 4) { box = Rectangle.Empty; Invalidate(); return; }
            int edge, px;
            Measure(box, out edge, out px);
            string msg = "Black area: " + Edge.Names[edge] + " side, " + px + " pixels" +
                         (cmPerPx > 0 ? " (about " + (px * cmPerPx).ToString("0.0") + " cm)" : "") + ".\n\nUse this?";
            if (MessageBox.Show(this, msg, "ScreenFit", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                ResultEdge = edge;
                ResultPx = px;
                DialogResult = DialogResult.OK;
                Close();
            }
            else { box = Rectangle.Empty; Invalidate(); }
        }

        Point Clamp(Point p)
        {
            return new Point(Math.Max(0, Math.Min(ClientSize.Width, p.X)), Math.Max(0, Math.Min(ClientSize.Height, p.Y)));
        }

        /// Which side the box hangs on, and how far it reaches into the screen.
        void Measure(Rectangle b, out int edge, out int px)
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            int[] gap = { b.Left, b.Top, w - b.Right, h - b.Bottom };   // left, top, right, bottom
            edge = 0;
            for (int i = 1; i < 4; i++) if (gap[i] < gap[edge]) edge = i;
            if (gap.Count(g => g <= 8) >= 2)   // touches a corner: use the side the box runs along
                edge = b.Width >= b.Height
                    ? (gap[Edge.Bottom] <= gap[Edge.Top] ? Edge.Bottom : Edge.Top)
                    : (gap[Edge.Right] <= gap[Edge.Left] ? Edge.Right : Edge.Left);
            switch (edge)
            {
                case Edge.Left: px = b.Right; break;
                case Edge.Top: px = b.Bottom; break;
                case Edge.Right: px = w - b.Left; break;
                default: px = h - b.Top; break;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var center = new StringFormat { Alignment = StringAlignment.Center })
            {
                var area = new RectangleF(40, ClientSize.Height / 2 - 170, ClientSize.Width - 80, 60);
                g.DrawString("Drag a box over the black area", big, Brushes.White, area, center);
                area = new RectangleF(40, ClientSize.Height / 2 - 105, ClientSize.Width - 80, 100);
                g.DrawString("Start at the edge of the screen and pull the box to the line where the black part ends.\n" +
                             "Right-click or Esc to cancel.", small, Brushes.Gainsboro, area, center);
            }
            if (box.Width <= 0 && box.Height <= 0) return;

            using (var fill = new SolidBrush(Color.FromArgb(220, 50, 50))) g.FillRectangle(fill, box);
            using (var pen = new Pen(Color.Yellow, 3)) g.DrawRectangle(pen, box);
            int edge, px;
            Measure(box, out edge, out px);
            string label = Edge.Names[edge] + "  \u00b7  " + px + " px" + (cmPerPx > 0 ? "  \u00b7  " + (px * cmPerPx).ToString("0.0") + " cm" : "");
            var size = g.MeasureString(label, small);
            float x, y;
            switch (edge)
            {
                case Edge.Left: x = box.Right + 10; y = box.Top + box.Height / 2f - size.Height / 2; break;
                case Edge.Right: x = box.Left - size.Width - 10; y = box.Top + box.Height / 2f - size.Height / 2; break;
                case Edge.Top: x = box.Left + 10; y = box.Bottom + 8; break;
                default: x = box.Left + 10; y = box.Top - size.Height - 8; break;
            }
            x = Math.Max(4, Math.Min(ClientSize.Width - size.Width - 4, x));
            y = Math.Max(4, Math.Min(ClientSize.Height - size.Height - 4, y));
            g.DrawString(label, small, Brushes.White, x, y);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { big.Dispose(); small.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// Shows a big number in the middle of each screen for a moment.
    class IdentifyForm : Form
    {
        readonly MonitorInfo screen;

        public IdentifyForm(MonitorInfo screen)
        {
            this.screen = screen;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(0, 95, 184);
            var size = new Size(380, 240);
            Bounds = new Rectangle(screen.Bounds.Left + (screen.Bounds.Width - size.Width) / 2,
                                   screen.Bounds.Top + (screen.Bounds.Height - size.Height) / 2, size.Width, size.Height);
            var t = new Timer { Interval = 2500 };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); Close(); };
            t.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var f1 = new Font("Segoe UI", 64f, FontStyle.Bold))
            using (var f2 = new Font("Segoe UI", 13f))
            using (var c = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString(screen.Number.ToString(), f1, Brushes.White, new RectangleF(0, 20, Width, 130), c);
                g.DrawString((screen.Model ?? "") + (screen.Primary ? "  (main)" : ""), f2, Brushes.White, new RectangleF(0, 160, Width, 60), c);
            }
        }
    }

    /// "Keep this orientation?" with a countdown that turns the screen back when nobody answers.
    class KeepDialog : Form
    {
        int secondsLeft = 15;
        readonly Label text;
        readonly Timer timer = new Timer { Interval = 1000 };

        public KeepDialog()
        {
            Text = "ScreenFit";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(16);
            Font = new Font("Segoe UI", 10f);

            text = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
            var keep = new Button { Text = "Keep it", DialogResult = DialogResult.OK, AutoSize = true };
            var undo = new Button { Text = "Turn it back", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            buttons.Controls.Add(keep);
            buttons.Controls.Add(undo);
            var layout = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill };
            layout.Controls.Add(text);
            layout.Controls.Add(buttons);
            Controls.Add(layout);
            AcceptButton = keep;
            CancelButton = undo;

            timer.Tick += (s, e) =>
            {
                if (--secondsLeft <= 0) { timer.Stop(); DialogResult = DialogResult.Cancel; }
                else ShowText();
            };
            ShowText();
            timer.Start();
        }

        void ShowText() { text.Text = "Keep this screen orientation?\nIt turns back in " + secondsLeft + " seconds."; }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
