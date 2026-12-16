using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace Beamline
{
    // ---------------------------------------------------------------- console-style icon bar
    class IconBar : Control
    {
        public class Item
        {
            public string Label;
            public Action<Graphics, Rectangle, Pen, Brush> Icon;
            public Action Click;
            public Func<bool> Active;
        }

        public readonly List<Item> Items = new List<Item>();
        public bool ShowLabels = true;
        public int ItemWidth;          // 0 = share the width evenly
        int hover = -1;
        readonly ToolTip tip = new ToolTip();

        public IconBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
        }

        public void Add(string label, Action<Graphics, Rectangle, Pen, Brush> icon, Action click, Func<bool> active = null)
        {
            Items.Add(new Item { Label = label, Icon = icon, Click = click, Active = active });
        }

        Rectangle ItemRect(int i)
        {
            int n = Math.Max(1, Items.Count);
            if (ItemWidth > 0)
            {
                int total = ItemWidth * n, x0 = (Width - total) / 2;
                return new Rectangle(x0 + i * ItemWidth, 0, ItemWidth, Height);
            }
            int w = Width / n;
            return new Rectangle(i * w, 0, w, Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var small = new Font("Segoe UI", 7.75f))
                for (int i = 0; i < Items.Count; i++)
                {
                    var it = Items[i];
                    var r = ItemRect(i);
                    bool act = it.Active != null && it.Active();
                    if (act) using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
                    else if (i == hover) using (var b = new SolidBrush(Color.FromArgb(30, 30, 32))) g.FillRectangle(b, r);
                    if (!ShowLabels) using (var p = new Pen(Theme.Border)) g.DrawLine(p, r.Right - 1, r.Y + 4, r.Right - 1, r.Bottom - 4);
                    int isz = Theme.S(26);
                    var ir = ShowLabels ? new Rectangle(r.X + (r.Width - isz) / 2, r.Y + Theme.S(8), isz, isz)
                                        : new Rectangle(r.X + (r.Width - isz) / 2, r.Y + (r.Height - isz) / 2, isz, isz);
                    using (var p = new Pen(Theme.Text, 1.6f)) using (var b = new SolidBrush(Theme.Text))
                        if (it.Icon != null) it.Icon(g, ir, p, b);
                    if (ShowLabels)
                        TextRenderer.DrawText(g, it.Label, small, new Rectangle(r.X - 4, ir.Bottom + Theme.S(4), r.Width + 8, Theme.S(18)), Theme.Text,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                }
        }

        int Hit(Point p) { for (int i = 0; i < Items.Count; i++) if (ItemRect(i).Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h != hover) { hover = h; Invalidate(); tip.SetToolTip(this, h >= 0 && !ShowLabels ? Items[h].Label : ""); }
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h >= 0 && e.Button == MouseButtons.Left && Items[h].Click != null) { Items[h].Click(); Invalidate(); }
        }

        // ---- simple line icons
        public static void ArrowLeft(Graphics g, Rectangle r, Pen p, Brush b)
        {
            int y = r.Y + r.Height / 2;
            g.DrawLine(p, r.X + 2, y, r.Right - 2, y);
            g.DrawLine(p, r.X + 2, y, r.X + 9, y - 7); g.DrawLine(p, r.X + 2, y, r.X + 9, y + 7);
        }
        public static void ArrowRight(Graphics g, Rectangle r, Pen p, Brush b)
        {
            int y = r.Y + r.Height / 2;
            g.DrawLine(p, r.X + 2, y, r.Right - 2, y);
            g.DrawLine(p, r.Right - 2, y, r.Right - 9, y - 7); g.DrawLine(p, r.Right - 2, y, r.Right - 9, y + 7);
        }
        public static void Bulb(Graphics g, Rectangle r, Pen p, Brush b)
        {
            int cx = r.X + r.Width / 2, d = r.Width * 6 / 10;
            g.DrawEllipse(p, cx - d / 2, r.Y, d, d);
            g.DrawLine(p, cx - d / 4, r.Y + d - 1, cx - d / 4, r.Bottom - 5);
            g.DrawLine(p, cx + d / 4, r.Y + d - 1, cx + d / 4, r.Bottom - 5);
            g.DrawLine(p, cx - d / 4, r.Bottom - 5, cx + d / 4, r.Bottom - 5);
            g.DrawLine(p, cx - d / 6, r.Bottom - 1, cx + d / 6, r.Bottom - 1);
        }
        public static void Crosshair(Graphics g, Rectangle r, Pen p, Brush b)
        {
            var q = Rectangle.Inflate(r, -3, -3);
            g.DrawRectangle(p, q);
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            g.DrawLine(p, cx, r.Y, cx, r.Bottom); g.DrawLine(p, r.X, cy, r.Right, cy);
            g.DrawRectangle(p, cx - 4, cy - 4, 8, 8);
        }
        static void Cells(Graphics g, Rectangle r, Pen p, Brush b, Func<int, bool> filled)
        {
            int cw = (r.Width - 4) / 3, ch = (r.Height - 6) / 2;
            for (int i = 0; i < 6; i++)
            {
                var c = new Rectangle(r.X + (i % 3) * (cw + 2), r.Y + 3 + (i / 3) * (ch + 2), cw, ch);
                if (filled(i)) g.FillRectangle(b, c); else g.DrawRectangle(p, c.X, c.Y, c.Width - 1, c.Height - 1);
            }
        }
        public static void GridEmpty(Graphics g, Rectangle r, Pen p, Brush b) { Cells(g, r, p, b, i => false); }
        public static void GridFull(Graphics g, Rectangle r, Pen p, Brush b) { Cells(g, r, p, b, i => true); }
        public static void GridOdd(Graphics g, Rectangle r, Pen p, Brush b) { Cells(g, r, p, b, i => (i % 3 + i / 3) % 2 == 0); }
        public static void GridEven(Graphics g, Rectangle r, Pen p, Brush b) { Cells(g, r, p, b, i => (i % 3 + i / 3) % 2 == 1); }
        public static void Eraser(Graphics g, Rectangle r, Pen p, Brush b)
        {
            var q = Rectangle.Inflate(r, -4, -4);
            g.DrawLine(p, q.X, q.Y, q.Right, q.Bottom); g.DrawLine(p, q.Right, q.Y, q.X, q.Bottom);
            g.DrawEllipse(p, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
        }
        public static void Sliders(Graphics g, Rectangle r, Pen p, Brush b)
        {
            int[] knob = { 9, 16, 6 };
            for (int i = 0; i < 3; i++)
            {
                int x = r.X + 4 + i * (r.Width - 8) / 2;
                g.DrawLine(p, x, r.Y + 1, x, r.Bottom - 1);
                g.DrawRectangle(p, x - 4, r.Y + knob[i], 8, 5);
            }
        }
        public static void Swatch(Graphics g, Rectangle r, Pen p, Brush b)
        {
            var cols = new[] { Color.FromArgb(220, 60, 60), Color.FromArgb(240, 200, 60), Color.FromArgb(60, 120, 230) };
            for (int i = 0; i < 3; i++)
            {
                var st = g.Save();
                g.TranslateTransform(r.X + 6, r.Bottom - 2);
                g.RotateTransform(-25 + i * 25);
                using (var bb = new SolidBrush(cols[i])) g.FillRectangle(bb, -3, -r.Height + 4, 7, r.Height - 6);
                g.DrawRectangle(p, -3, -r.Height + 4, 7, r.Height - 6);
                g.Restore(st);
            }
        }
        public static void Beam(Graphics g, Rectangle r, Pen p, Brush b)
        {
            g.DrawRectangle(p, r.X + r.Width / 2 - 4, r.Y, 8, 6);
            g.DrawLine(p, r.X + r.Width / 2 - 4, r.Y + 6, r.X + 1, r.Bottom - 1);
            g.DrawLine(p, r.X + r.Width / 2 + 4, r.Y + 6, r.Right - 1, r.Bottom - 1);
            g.DrawArc(p, r.X + 1, r.Bottom - 6, r.Width - 2, 8, 0, 180);
        }
        public static void FxIcon(Graphics g, Rectangle r, Pen p, Brush b)
        {
            g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            using (var f = new Font("Segoe UI", r.Height * 0.42f, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, "Fx", f, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        public static void Plus(Graphics g, Rectangle r, Pen p, Brush b)
        {
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            g.DrawLine(p, cx, r.Y + 3, cx, r.Bottom - 3); g.DrawLine(p, r.X + 3, cy, r.Right - 3, cy);
        }
    }

    // ---------------------------------------------------------------- colour wheel + brightness bar
    class ColorWheel : Control
    {
        public double Hue, Sat, Val = 1;       // 0..1
        public Action<double, double, double> Changed;   // r, g, b
        public Action Released;
        Bitmap wheel;
        int dragging;   // 0 none, 1 wheel, 2 bar

        public ColorWheel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
        }

        int D { get { return Math.Max(40, Math.Min(Height - Theme.S(44), Width - Theme.S(60))); } }
        Rectangle WheelRect { get { return new Rectangle(Theme.S(6), Theme.S(4), D, D); } }
        Rectangle BarRect { get { var w = WheelRect; return new Rectangle(w.Right + Theme.S(18), w.Y + Theme.S(4), Theme.S(24), w.Height - Theme.S(8)); } }

        public void SetRgb(double r, double g, double b)
        {
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn;
            Val = mx; Sat = mx <= 0 ? 0 : d / mx;
            double h = 0;
            if (d > 0)
            {
                if (mx == r) h = ((g - b) / d) % 6; else if (mx == g) h = (b - r) / d + 2; else h = (r - g) / d + 4;
                h /= 6; if (h < 0) h += 1;
            }
            Hue = h;
            Invalidate();
        }

        public void GetRgb(out double r, out double g, out double b)
        {
            float fr, fg, fb;
            Px.Hsv((float)Hue, (float)Sat, (float)Val, out fr, out fg, out fb);
            r = fr; g = fg; b = fb;
        }

        void MakeWheel()
        {
            int d = D;
            if (wheel != null && wheel.Width == d) return;
            if (wheel != null) wheel.Dispose();
            wheel = new Bitmap(d, d, PixelFormat.Format32bppArgb);
            var data = wheel.LockBits(new Rectangle(0, 0, d, d), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var px = new int[d * d];
            double rad = d / 2.0;
            for (int y = 0; y < d; y++)
                for (int x = 0; x < d; x++)
                {
                    double dx = x + 0.5 - rad, dy = rad - (y + 0.5), dist = Math.Sqrt(dx * dx + dy * dy) / rad;
                    if (dist > 1.0) { px[y * d + x] = 0; continue; }
                    double h = Math.Atan2(dy, dx) / (2 * Math.PI); if (h < 0) h += 1;
                    float r, g, b;
                    Px.Hsv((float)h, (float)dist, 1f, out r, out g, out b);
                    int a = dist > 0.985 ? (int)(255 * (1 - (dist - 0.985) / 0.015)) : 255;
                    px[y * d + x] = (a << 24) | ((int)(r * 255) << 16) | ((int)(g * 255) << 8) | (int)(b * 255);
                }
            System.Runtime.InteropServices.Marshal.Copy(px, 0, data.Scan0, px.Length);
            wheel.UnlockBits(data);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            MakeWheel();
            var w = WheelRect;
            g.DrawImage(wheel, w.X, w.Y);
            // marker
            double ang = Hue * 2 * Math.PI, rr = Sat * w.Width / 2.0;
            int mx = (int)(w.X + w.Width / 2.0 + Math.Cos(ang) * rr), my = (int)(w.Y + w.Height / 2.0 - Math.Sin(ang) * rr);
            g.DrawRectangle(Pens.Black, mx - 8, my - 8, 16, 16);
            g.DrawRectangle(Pens.White, mx - 7, my - 7, 14, 14);
            // brightness bar
            var b = BarRect;
            float hr, hg, hb; Px.Hsv((float)Hue, (float)Sat, 1f, out hr, out hg, out hb);
            using (var lg = new LinearGradientBrush(b, Color.FromArgb((int)(hr * 255), (int)(hg * 255), (int)(hb * 255)), Color.Black, LinearGradientMode.Vertical))
                g.FillRectangle(lg, b);
            g.DrawRectangle(Pens.DimGray, b);
            int by = b.Y + (int)((1 - Val) * b.Height);
            g.FillPolygon(Brushes.White, new[] { new Point(b.X - 7, by - 5), new Point(b.X - 1, by), new Point(b.X - 7, by + 5) });
            g.FillPolygon(Brushes.White, new[] { new Point(b.Right + 7, by - 5), new Point(b.Right + 1, by), new Point(b.Right + 7, by + 5) });
            // preview + readout
            double r, gg, bb; GetRgb(out r, out gg, out bb);
            var pv = new Rectangle(Theme.S(10), w.Bottom + Theme.S(14), Theme.S(100), Theme.S(18));
            using (var br = new SolidBrush(Color.FromArgb((int)(r * 255), (int)(gg * 255), (int)(bb * 255)))) g.FillRectangle(br, pv);
            g.DrawRectangle(Pens.DimGray, pv);
            using (var f = new Font("Segoe UI", 8.5f))
                TextRenderer.DrawText(g, "R: " + (int)Math.Round(r * 255) + "      G: " + (int)Math.Round(gg * 255) + "      B: " + (int)Math.Round(bb * 255),
                    f, new Point(pv.Right + Theme.S(24), pv.Y + 1), Theme.Text);
        }

        void Pick(Point p)
        {
            if (dragging == 1)
            {
                var w = WheelRect;
                double dx = p.X - (w.X + w.Width / 2.0), dy = (w.Y + w.Height / 2.0) - p.Y;
                double h = Math.Atan2(dy, dx) / (2 * Math.PI); if (h < 0) h += 1;
                Hue = h; Sat = Math.Min(1, Math.Sqrt(dx * dx + dy * dy) / (w.Width / 2.0));
                if (Val < 0.02) Val = 1;
            }
            else if (dragging == 2)
            {
                var b = BarRect;
                Val = Math.Max(0, Math.Min(1, 1 - (p.Y - b.Y) / (double)b.Height));
            }
            Invalidate();
            if (Changed != null) { double r, g, bl; GetRgb(out r, out g, out bl); Changed(r, g, bl); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var w = WheelRect; var b = BarRect;
            double dx = e.X - (w.X + w.Width / 2.0), dy = e.Y - (w.Y + w.Height / 2.0);
            if (Math.Sqrt(dx * dx + dy * dy) <= w.Width / 2.0 + 4) dragging = 1;
            else if (Rectangle.Inflate(b, Theme.S(10), Theme.S(6)).Contains(e.Location)) dragging = 2;
            else return;
            Capture = true;
            Pick(e.Location);
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging != 0) Pick(e.Location); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging == 0) return;
            dragging = 0; Capture = false;
            if (Released != null) Released();
        }
        protected override void Dispose(bool disposing) { if (disposing && wheel != null) wheel.Dispose(); base.Dispose(disposing); }
    }

    // ---------------------------------------------------------------- numbered group grid
    class GroupGrid : Control
    {
        public List<Group> Groups = new List<Group>();
        public Func<List<int>> Selection;
        public Action<Group, bool> GroupClicked;          // group, ctrl held
        public Action<int> EmptyClicked;                  // slot number
        public Action<Group, Point> GroupMenu;
        public int Cols = 6;
        int hover = -1;

        public GroupGrid()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
        }

        int TileH { get { return Theme.S(70); } }
        int Gap { get { return Theme.S(2); } }

        public int Slots
        {
            get
            {
                int max = Groups.Count == 0 ? 0 : Groups.Max(g => g.Number);
                int rows = Math.Max(4, (max + Cols) / Cols);   // always at least one spare row
                return rows * Cols;
            }
        }

        // give unnumbered groups the first free slots
        public void Number()
        {
            var used = new HashSet<int>(Groups.Where(g => g.Number > 0).Select(g => g.Number));
            int n = 1;
            foreach (var g in Groups.Where(g => g.Number <= 0)) { while (used.Contains(n)) n++; g.Number = n; used.Add(n); }
            Height = (Slots / Cols) * (TileH + Gap);
        }

        Rectangle SlotRect(int slot)   // slot is 1-based
        {
            int i = slot - 1, tw = (Width - (Cols - 1) * Gap) / Cols;
            return new Rectangle((i % Cols) * (tw + Gap), (i / Cols) * (TileH + Gap), tw, TileH);
        }

        Group At(int slot) { foreach (var g in Groups) if (g.Number == slot) return g; return null; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var gr = e.Graphics;
            gr.Clear(BackColor);
            var sel = Selection != null ? Selection() : new List<int>();
            var selSet = new HashSet<int>(sel);
            using (var small = new Font("Segoe UI", 7f))
            using (var name = new Font("Segoe UI", 8.5f))
                for (int s = 1; s <= Slots; s++)
                {
                    var r = SlotRect(s);
                    var g = At(s);
                    bool isSel = g != null && g.Ids.Count > 0 && g.Ids.Count == selSet.Count && g.Ids.All(selSet.Contains);
                    using (var b = new SolidBrush(g != null ? (s == hover ? Color.FromArgb(52, 52, 55) : Theme.Tile) : Theme.TileEmpty)) gr.FillRectangle(b, r);
                    using (var p = new Pen(g != null ? Color.FromArgb(48, 48, 50) : Color.FromArgb(44, 44, 48))) gr.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
                    int strip = Theme.S(13);
                    Color numCol = Theme.Dim;
                    if (g != null && g.Color != 0)
                    {
                        var c = Color.FromArgb(255, Color.FromArgb(g.Color));
                        using (var b = new SolidBrush(c)) gr.FillRectangle(b, r.X, r.Y, r.Width, strip);
                        numCol = c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 140 ? Color.Black : Color.White;
                    }
                    else if (g != null) numCol = Theme.Text;
                    TextRenderer.DrawText(gr, s.ToString(), small, new Point(r.X + 2, r.Y), numCol);
                    if (g != null)
                        TextRenderer.DrawText(gr, g.Name, name, new Rectangle(r.X + 3, r.Y + strip, r.Width - 6, r.Height - strip - 2), Theme.Text,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                    if (isSel) using (var p = new Pen(Color.FromArgb(220, 50, 50), 2)) gr.DrawRectangle(p, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
                }
        }

        int Hit(Point p) { for (int s = 1; s <= Slots; s++) if (SlotRect(s).Contains(p)) return s; return -1; }

        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int s = Hit(e.Location);
            if (s < 0) return;
            var g = At(s);
            if (e.Button == MouseButtons.Right) { if (g != null && GroupMenu != null) GroupMenu(g, e.Location); return; }
            if (e.Button != MouseButtons.Left) return;
            if (g != null) { if (GroupClicked != null) GroupClicked(g, (ModifierKeys & Keys.Control) != 0); }
            else if (EmptyClicked != null) EmptyClicked(s);
            Invalidate();
        }
    }
}
