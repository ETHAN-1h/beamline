using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Beamline
{
    // ---------------------------------------------------------------- LED preview
    class LedView : Control
    {
        WriteableBitmap frame, mask;
        int fw, fh, maskCell = -1;
        static readonly IBrush Bg = Pal.B(10, 10, 12);

        public LedView()
        {
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
            ClipToBounds = true;
        }

        public void SetFrame(byte[] rgb, int w, int h)
        {
            if (w <= 0 || h <= 0 || rgb.Length < w * h * 3) return;
            if (frame == null || fw != w || fh != h)
            {
                frame?.Dispose();
                frame = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                fw = w; fh = h; maskCell = -1;
            }
            using (var fb = frame.Lock())
            {
                var px = new byte[fb.RowBytes * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int s = (y * w + x) * 3, d = y * fb.RowBytes + x * 4;
                        px[d] = rgb[s + 2]; px[d + 1] = rgb[s + 1]; px[d + 2] = rgb[s]; px[d + 3] = 255;
                    }
                Marshal.Copy(px, 0, fb.Address, px.Length);
            }
            InvalidateVisual();
        }

        public override void Render(DrawingContext ctx)
        {
            var b = Bounds;
            ctx.FillRectangle(Bg, new Rect(b.Size));
            if (frame == null) return;
            double m = 16;
            double cell = Math.Min((b.Width - 2 * m) / fw, (b.Height - 2 * m) / fh);
            if (cell <= 0) return;
            if (cell >= 3) cell = Math.Floor(cell);
            double dw = cell * fw, dh = cell * fh;
            double x0 = Math.Round((b.Width - dw) / 2), y0 = Math.Round((b.Height - dh) / 2);
            var dst = new Rect(x0, y0, dw, dh);
            ctx.DrawImage(frame, new Rect(0, 0, fw, fh), dst);
            if (cell >= 5)
            {
                int c = (int)cell;
                if (mask == null || maskCell != c) BuildMask(c);
                ctx.DrawImage(mask, new Rect(0, 0, fw * c, fh * c), dst);
            }
            ctx.DrawRectangle(null, new Pen(Pal.B(Pal.Border)), dst.Inflate(1));
        }

        // dark frame with round holes, laid over the pixels so they look like LEDs
        void BuildMask(int c)
        {
            mask?.Dispose();
            int w = fw * c, h = fh * c;
            mask = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            var cellA = new byte[c * c];
            double inset = Math.Max(1, c * 0.12), r = c / 2.0 - inset;
            for (int y = 0; y < c; y++)
                for (int x = 0; x < c; x++)
                {
                    double dx = x + 0.5 - c / 2.0, dy = y + 0.5 - c / 2.0, d = Math.Sqrt(dx * dx + dy * dy);
                    double a = d <= r - 0.5 ? 0 : (d >= r + 0.5 ? 1 : d - (r - 0.5));
                    cellA[y * c + x] = (byte)(a * 255);
                }
            using (var fb = mask.Lock())
            {
                var px = new byte[fb.RowBytes * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        byte a = cellA[(y % c) * c + (x % c)];
                        int o = y * fb.RowBytes + x * 4;
                        // premultiplied (10,10,12) at alpha a
                        px[o] = (byte)(12 * a / 255); px[o + 1] = (byte)(10 * a / 255); px[o + 2] = (byte)(10 * a / 255); px[o + 3] = a;
                    }
                Marshal.Copy(px, 0, fb.Address, px.Length);
            }
            maskCell = c;
        }
    }

    // ---------------------------------------------------------------- fixture tiles
    class FixtureView : Control
    {
        public Rig Rig;
        public Action<List<int>> SelectionChanged;
        public bool GridLayout;          // user override: ignore the stage plan
        int lastClicked = -1, tipFor = -1;
        Point? bandStart;
        Rect band;
        double scroll;

        static readonly IBrush Bg = Pal.B(14, 14, 17), TileB = Pal.B(Pal.Tile), White = Brushes.White;
        static readonly Pen BorderPen = new Pen(Pal.B(Pal.Border)), SelPen = new Pen(Pal.B(Pal.SelRed), 3);
        static readonly IBrush ProgDot = Pal.B(255, 70, 70);

        const double TileW = 84, TileH = 92, Gap = 8;

        public FixtureView() { ClipToBounds = true; Focusable = true; }

        int Cols { get { return Math.Max(1, (int)((Bounds.Width - Gap) / (TileW + Gap))); } }
        bool PlanMode(List<Fixture> list) { return !GridLayout && list.Count(f => f.OnPlan) >= 2; }
        List<Fixture> Snapshot() { lock (Rig.Lock) return Rig.Fixtures.OrderBy(f => f.Id).ToList(); }

        Rect[] TileLayout(List<Fixture> list)
        {
            var rects = new Rect[list.Count];
            if (!PlanMode(list))
            {
                int cols = Cols;
                for (int i = 0; i < list.Count; i++)
                    rects[i] = new Rect(Gap + (i % cols) * (TileW + Gap), Gap + 4 + (i / cols) * (TileH + Gap) - scroll, TileW, TileH);
                return rects;
            }
            var placed = list.Where(f => f.OnPlan).ToList();
            var loose = list.Where(f => !f.OnPlan).ToList();
            double W = Bounds.Width, H = Bounds.Height, m = 8;
            var nn = placed.Select(a => placed.Where(b => b != a).Select(b => Math.Sqrt((a.PlanX - b.PlanX) * (a.PlanX - b.PlanX) + (a.PlanY - b.PlanY) * (a.PlanY - b.PlanY)))
                                              .DefaultIfEmpty(1).Min()).OrderBy(d => d).ToList();
            double spacing = Math.Max(0.01, nn[nn.Count / 2]);
            float x0 = placed.Min(f => f.PlanX), x1 = placed.Max(f => f.PlanX), y0 = placed.Min(f => f.PlanY), y1 = placed.Max(f => f.PlanY);
            double strip = 0, sTile = 46;
            int per = Math.Max(1, (int)((W - m) / (sTile + 4)));
            if (loose.Count > 0) strip = ((loose.Count + per - 1) / per) * (sTile + 4) + 22;
            double tile = 60, scale = 1;
            for (int pass = 0; pass < 3; pass++)
            {
                double sx = (W - 2 * m - tile) / Math.Max(0.01, x1 - x0), sy = (H - strip - 2 * m - tile) / Math.Max(0.01, y1 - y0);
                scale = Math.Max(0.01, Math.Min(sx, sy));
                tile = Math.Max(26, Math.Min(84, spacing * scale * 0.92));
            }
            double usedW = (x1 - x0) * scale + tile, usedH = (y1 - y0) * scale + tile;
            double ox = (W - usedW) / 2, oy = (H - strip - usedH) / 2;
            int k = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                if (f.OnPlan) rects[i] = new Rect(ox + (f.PlanX - x0) * scale, oy + (f.PlanY - y0) * scale, tile, tile);
                else { rects[i] = new Rect(m + (k % per) * (sTile + 4), H - strip + 20 + (k / per) * (sTile + 4), sTile, sTile); k++; }
            }
            return rects;
        }

        double ContentHeight(List<Fixture> list)
        {
            if (PlanMode(list)) return 0;
            int rows = (list.Count + Cols - 1) / Cols;
            return Gap + rows * (TileH + Gap) + 8;
        }

        public override void Render(DrawingContext ctx)
        {
            ctx.FillRectangle(Bg, new Rect(Bounds.Size));
            if (Rig == null) return;
            var list = Snapshot();
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, ContentHeight(list) - Bounds.Height)));
            if (list.Count == 0)
            {
                Pal.DrawText(ctx, "No fixtures patched yet — open the Patch tab to add fixtures.", 12, Pal.B(Pal.Dim), new Rect(Bounds.Size));
                return;
            }
            var rects = TileLayout(list);
            bool plan = PlanMode(list);
            if (plan && list.Any(f => !f.OnPlan))
            {
                double top = rects.Where((r, i) => !list[i].OnPlan).Min(r => r.Y) - 20;
                ctx.DrawLine(BorderPen, new Point(8, top), new Point(Bounds.Width - 8, top));
                Pal.DrawText(ctx, "Not on the stage plan", 11, Pal.B(Pal.Dim), new Rect(8, top + 2, 300, 16), TextAlignment.Left);
            }
            Dictionary<int, Dictionary<string, double>> outv;
            lock (Rig.Lock) outv = Rig.Out;
            var sel = new HashSet<int>(Rig.Selection);
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                var r = rects[i];
                if (r.Bottom < 0 || r.Y > Bounds.Height) continue;
                Dictionary<string, double> v;
                if (!outv.TryGetValue(f.Id, out v)) v = new Dictionary<string, double>();
                bool isSel = sel.Contains(f.Id), compact = r.Height < 70;
                ctx.FillRectangle(TileB, r);
                ctx.DrawRectangle(null, isSel ? SelPen : BorderPen, isSel ? r.Deflate(1.5) : r.Deflate(0.5));
                var c = BeamColor(f, v);
                double d = compact ? r.Width * 0.56 : 36;
                var center = compact ? new Point(r.X + r.Width / 2, r.Y + r.Height / 2 + 4) : new Point(r.X + r.Width / 2, r.Y + 18 + d / 2);
                ctx.DrawEllipse(new SolidColorBrush(c), BorderPen, center, d / 2, d / 2);
                bool inProg = Rig.InProg(f.Id);
                if (compact)
                {
                    Pal.DrawText(ctx, f.Id.ToString(), 9, f.T == null ? Brushes.Orange : Pal.B(Pal.Text), new Rect(r.X + 2, r.Y, r.Width, 12), TextAlignment.Left);
                    if (inProg) ctx.DrawEllipse(ProgDot, null, new Point(r.Right - 6, r.Y + 6), 2.5, 2.5);
                    continue;
                }
                double pan, tilt;
                bool hasPan = v.TryGetValue("Pan", out pan), hasTilt = v.TryGetValue("Tilt", out tilt);
                if (f.T != null && (hasPan || hasTilt))
                {
                    var box = new Rect(r.Right - 20, r.Y + 4, 16, 16);
                    ctx.DrawRectangle(null, BorderPen, box);
                    ctx.DrawEllipse(White, null, new Point(box.X + pan * 16, box.Y + tilt * 16), 2, 2);
                }
                if (inProg) ctx.DrawEllipse(ProgDot, null, new Point(r.X + 8, r.Bottom - 9), 3.5, 3.5);
                Pal.DrawText(ctx, f.Id.ToString(), 12, Pal.B(Pal.Text), new Rect(r.X + 4, r.Y + 2, r.Width - 26, 16), TextAlignment.Left, bold: true);
                Pal.DrawText(ctx, f.T == null ? "⚠ " + f.Name : f.Name, 10, f.T == null ? Brushes.Orange : Pal.B(Pal.Dim),
                    new Rect(r.X + 2, r.Bottom - 20, r.Width - 4, 18));
            }
            if (bandStart != null)
                ctx.DrawRectangle(null, new Pen(Pal.B(Pal.SelRed), 1, new DashStyle(new double[] { 4, 3 }, 0)), band);
            double ch = ContentHeight(list);
            if (ch > Bounds.Height)   // scroll indicator
            {
                double th = Bounds.Height * Bounds.Height / ch, ty = scroll / ch * Bounds.Height;
                ctx.FillRectangle(Pal.B(70, 70, 74), new Rect(Bounds.Width - 4, ty, 3, th));
            }
        }

        public static Color BeamColor(Fixture f, Dictionary<string, double> v)
        {
            double r = 1, g = 1, b = 1, x;
            bool hasMix = false;
            if (v.ContainsKey("Red") || v.ContainsKey("Green") || v.ContainsKey("Blue")) { hasMix = true; r = Get(v, "Red"); g = Get(v, "Green"); b = Get(v, "Blue"); }
            if (v.TryGetValue("White", out x)) { if (!hasMix) { r = g = b = 0; } r += x; g += x; b += x; hasMix = true; }
            if (v.TryGetValue("CoolWhite", out x)) { if (!hasMix) { r = g = b = 0; } r += x * 0.85; g += x * 0.92; b += x; hasMix = true; }
            if (v.TryGetValue("WarmWhite", out x)) { if (!hasMix) { r = g = b = 0; } r += x; g += x * 0.78; b += x * 0.5; hasMix = true; }
            if (v.TryGetValue("Lime", out x)) { r += x * 0.6; g += x; }
            if (v.TryGetValue("Amber", out x)) { r += x; g += x * 0.55; }
            if (v.TryGetValue("UV", out x)) { r += x * 0.35; b += x * 0.8; }
            if (!hasMix && f.T != null && f.T.Has("ColorWheel"))
            {
                var cd = f.T.Get("ColorWheel");
                int dmx = (int)Math.Round(Get(v, "ColorWheel") * 255);
                foreach (var rg in cd.Ranges)
                    if (dmx >= rg.From && dmx <= rg.To) { double cr, cg, cb; if (ColorNames.TryGet(rg.Name, out cr, out cg, out cb)) { r = cr; g = cg; b = cb; } break; }
            }
            if (!hasMix && f.T != null && v.ContainsKey("Cyan")) { r = 1 - Get(v, "Cyan"); g = 1 - Get(v, "Magenta"); b = 1 - Get(v, "Yellow"); }
            double dim = v.ContainsKey("Dimmer") ? Get(v, "Dimmer") : (v.ContainsKey("Control") ? Get(v, "Control") : 1);
            if (f.T != null && f.T.Has("Shutter") && f.T.Get("Shutter").Ranges.Count > 0)
            {
                int s = (int)Math.Round(Get(v, "Shutter") * 255);
                foreach (var rg in f.T.Get("Shutter").Ranges)
                    if (s >= rg.From && s <= rg.To && rg.Name.ToLower().Contains("closed")) dim = 0;
            }
            Func<double, byte> k = q => (byte)Math.Max(0, Math.Min(255, 18 + Math.Min(1, q) * dim * 237));
            return Color.FromRgb(k(r), k(g), k(b));
        }

        static double Get(Dictionary<string, double> v, string a) { double x; return v.TryGetValue(a, out x) ? x : 0; }

        int HitTest(Point p, List<Fixture> list)
        {
            var rects = TileLayout(list);
            for (int i = rects.Length - 1; i >= 0; i--) if (rects[i].Contains(p)) return i;
            return -1;
        }

        static bool Add(KeyModifiers m) { return (m & (KeyModifiers.Control | KeyModifiers.Meta)) != 0; }   // Ctrl on Windows, Cmd on Mac

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (Rig == null) return;
            var pt = e.GetCurrentPoint(this);
            if (pt.Properties.IsRightButtonPressed)
            {
                var plan = new MenuItem { Header = (GridLayout ? "   " : "✓ ") + "Stage plan layout (from ONYX)" };
                plan.Click += (s, a) => { GridLayout = false; InvalidateVisual(); };
                var grid = new MenuItem { Header = (GridLayout ? "✓ " : "   ") + "Grid layout" };
                grid.Click += (s, a) => { GridLayout = true; InvalidateVisual(); };
                var menu = new ContextMenu { ItemsSource = new[] { plan, grid } };
                menu.Open(this);
                return;
            }
            if (!pt.Properties.IsLeftButtonPressed) return;
            var list = Snapshot();
            int hit = HitTest(pt.Position, list);
            var sel = new List<int>(Rig.Selection);
            if (hit >= 0)
            {
                int id = list[hit].Id;
                if (Add(e.KeyModifiers)) { if (sel.Contains(id)) sel.Remove(id); else sel.Add(id); }
                else if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && lastClicked >= 0)
                {
                    int a = list.FindIndex(f => f.Id == lastClicked);
                    if (a < 0) a = hit;
                    for (int i = Math.Min(a, hit); i <= Math.Max(a, hit); i++) if (!sel.Contains(list[i].Id)) sel.Add(list[i].Id);
                }
                else sel = new List<int> { id };
                lastClicked = id;
                SelectionChanged?.Invoke(sel);
            }
            else { bandStart = pt.Position; band = new Rect(pt.Position, new Size(0, 0)); e.Pointer.Capture(this); }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (Rig == null) return;
            var p = e.GetPosition(this);
            if (bandStart == null)
            {
                var list = Snapshot();
                int h = HitTest(p, list);
                int id = h >= 0 ? list[h].Id : -1;
                if (id != tipFor)
                {
                    tipFor = id;
                    ToolTip.SetTip(this, h >= 0 ? list[h].Id + "  " + list[h].Name + "\n" + list[h].Type + "\n" + list[h].Universe + "." + list[h].Address : null);
                }
                return;
            }
            var s = bandStart.Value;
            band = new Rect(new Point(Math.Min(s.X, p.X), Math.Min(s.Y, p.Y)), new Point(Math.Max(s.X, p.X), Math.Max(s.Y, p.Y)));
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (bandStart == null) return;
            bandStart = null;
            e.Pointer.Capture(null);
            var list = Snapshot();
            var sel = Add(e.KeyModifiers) ? new List<int>(Rig.Selection) : new List<int>();
            if (band.Width > 3 || band.Height > 3)
            {
                var rects = TileLayout(list);
                for (int i = 0; i < list.Count; i++) if (rects[i].Intersects(band) && !sel.Contains(list[i].Id)) sel.Add(list[i].Id);
            }
            SelectionChanged?.Invoke(sel);
            InvalidateVisual();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            scroll -= e.Delta.Y * 60;
            InvalidateVisual();
        }
    }

    // ---------------------------------------------------------------- console-style icon bar
    delegate void IconDraw(DrawingContext g, Rect r, Pen p, IBrush b);

    class IconBar : Control
    {
        public class Item { public string Label; public IconDraw Icon; public Action Click; public Func<bool> Active; }
        public readonly List<Item> Items = new List<Item>();
        public bool ShowLabels = true;
        public double ItemWidth;          // 0 = share the width evenly
        int hover = -1;
        static readonly IBrush HoverB = Pal.B(30, 30, 32), Fg = Pal.B(Pal.Text), AccentB = Pal.B(Pal.Accent);
        static readonly Pen Sep = new Pen(Pal.B(Pal.Border)), IconPen = new Pen(Pal.B(Pal.Text), 1.6);
        public IBrush Background = Pal.B(Pal.Panel);

        public IconBar() { Cursor = new Cursor(StandardCursorType.Hand); }

        public void Add(string label, IconDraw icon, Action click, Func<bool> active = null)
        {
            Items.Add(new Item { Label = label, Icon = icon, Click = click, Active = active });
        }

        Rect ItemRect(int i)
        {
            int n = Math.Max(1, Items.Count);
            if (ItemWidth > 0) { double x0 = (Bounds.Width - ItemWidth * n) / 2; return new Rect(x0 + i * ItemWidth, 0, ItemWidth, Bounds.Height); }
            double w = Bounds.Width / n;
            return new Rect(i * w, 0, w, Bounds.Height);
        }

        public override void Render(DrawingContext ctx)
        {
            ctx.FillRectangle(Background, new Rect(Bounds.Size));
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                var r = ItemRect(i);
                bool act = it.Active != null && it.Active();
                if (act) ctx.FillRectangle(AccentB, r.Deflate(1));
                else if (i == hover) ctx.FillRectangle(HoverB, r);
                if (!ShowLabels) ctx.DrawLine(Sep, new Point(r.Right - 0.5, r.Y + 4), new Point(r.Right - 0.5, r.Bottom - 4));
                double isz = 26;
                var ir = ShowLabels ? new Rect(Math.Round(r.X + (r.Width - isz) / 2), r.Y + 8, isz, isz)
                                    : new Rect(Math.Round(r.X + (r.Width - isz) / 2), Math.Round(r.Y + (r.Height - isz) / 2), isz, isz);
                it.Icon?.Invoke(ctx, ir, IconPen, Fg);
                if (ShowLabels) Pal.DrawText(ctx, it.Label, 10.5, Fg, new Rect(r.X - 4, ir.Bottom + 4, r.Width + 8, 16));
            }
        }

        int Hit(Point p) { for (int i = 0; i < Items.Count; i++) if (ItemRect(i).Contains(p)) return i; return -1; }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            int h = Hit(e.GetPosition(this));
            if (h != hover) { hover = h; InvalidateVisual(); ToolTip.SetTip(this, h >= 0 && !ShowLabels ? Items[h].Label : null); }
        }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); hover = -1; InvalidateVisual(); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            int h = Hit(e.GetPosition(this));
            if (h >= 0 && Items[h].Click != null) { Items[h].Click(); InvalidateVisual(); }
        }

        // ---- simple line icons (same drawings as the Windows build)
        static Point P(double x, double y) { return new Point(x, y); }
        public static void ArrowLeft(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            double y = r.Y + r.Height / 2;
            g.DrawLine(p, P(r.X + 2, y), P(r.Right - 2, y));
            g.DrawLine(p, P(r.X + 2, y), P(r.X + 9, y - 7)); g.DrawLine(p, P(r.X + 2, y), P(r.X + 9, y + 7));
        }
        public static void ArrowRight(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            double y = r.Y + r.Height / 2;
            g.DrawLine(p, P(r.X + 2, y), P(r.Right - 2, y));
            g.DrawLine(p, P(r.Right - 2, y), P(r.Right - 9, y - 7)); g.DrawLine(p, P(r.Right - 2, y), P(r.Right - 9, y + 7));
        }
        public static void Bulb(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            double cx = r.X + r.Width / 2, d = r.Width * 0.6;
            g.DrawEllipse(null, p, P(cx, r.Y + d / 2), d / 2, d / 2);
            g.DrawLine(p, P(cx - d / 4, r.Y + d - 1), P(cx - d / 4, r.Bottom - 5));
            g.DrawLine(p, P(cx + d / 4, r.Y + d - 1), P(cx + d / 4, r.Bottom - 5));
            g.DrawLine(p, P(cx - d / 4, r.Bottom - 5), P(cx + d / 4, r.Bottom - 5));
            g.DrawLine(p, P(cx - d / 6, r.Bottom - 1), P(cx + d / 6, r.Bottom - 1));
        }
        public static void Crosshair(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            g.DrawRectangle(null, p, r.Deflate(3));
            double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            g.DrawLine(p, P(cx, r.Y), P(cx, r.Bottom)); g.DrawLine(p, P(r.X, cy), P(r.Right, cy));
            g.DrawRectangle(null, p, new Rect(cx - 4, cy - 4, 8, 8));
        }
        static void Cells(DrawingContext g, Rect r, Pen p, IBrush b, Func<int, bool> filled)
        {
            double cw = (r.Width - 4) / 3, ch = (r.Height - 6) / 2;
            for (int i = 0; i < 6; i++)
            {
                var c = new Rect(r.X + (i % 3) * (cw + 2), r.Y + 3 + (i / 3) * (ch + 2), cw, ch);
                if (filled(i)) g.FillRectangle(b, c); else g.DrawRectangle(null, p, c.Deflate(0.8));
            }
        }
        public static void GridEmpty(DrawingContext g, Rect r, Pen p, IBrush b) { Cells(g, r, p, b, i => false); }
        public static void GridFull(DrawingContext g, Rect r, Pen p, IBrush b) { Cells(g, r, p, b, i => true); }
        public static void GridOdd(DrawingContext g, Rect r, Pen p, IBrush b) { Cells(g, r, p, b, i => (i % 3 + i / 3) % 2 == 0); }
        public static void GridEven(DrawingContext g, Rect r, Pen p, IBrush b) { Cells(g, r, p, b, i => (i % 3 + i / 3) % 2 == 1); }
        public static void Eraser(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            var q = r.Deflate(5);
            g.DrawLine(p, q.TopLeft, q.BottomRight); g.DrawLine(p, q.TopRight, q.BottomLeft);
            g.DrawEllipse(null, p, r.Center, r.Width / 2 - 1, r.Height / 2 - 1);
        }
        public static void Sliders(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            double[] knob = { 9, 16, 6 };
            for (int i = 0; i < 3; i++)
            {
                double x = r.X + 4 + i * (r.Width - 8) / 2;
                g.DrawLine(p, P(x, r.Y + 1), P(x, r.Bottom - 1));
                g.FillRectangle(Pal.B(20, 20, 22), new Rect(x - 4, r.Y + knob[i], 8, 5));
                g.DrawRectangle(null, p, new Rect(x - 4, r.Y + knob[i], 8, 5));
            }
        }
        public static void Swatch(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            var cols = new[] { Color.FromRgb(220, 60, 60), Color.FromRgb(240, 200, 60), Color.FromRgb(60, 120, 230) };
            for (int i = 0; i < 3; i++)
            {
                var m = Matrix.CreateRotation((-25 + i * 25) * Math.PI / 180) * Matrix.CreateTranslation(r.X + 6, r.Bottom - 2);
                using (g.PushTransform(m))
                {
                    var card = new Rect(-3, -r.Height + 4, 7, r.Height - 6);
                    g.FillRectangle(new SolidColorBrush(cols[i]), card);
                    g.DrawRectangle(null, p, card);
                }
            }
        }
        public static void Beam(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            double cx = r.X + r.Width / 2;
            g.DrawRectangle(null, p, new Rect(cx - 4, r.Y, 8, 6));
            g.DrawLine(p, P(cx - 4, r.Y + 6), P(r.X + 1, r.Bottom - 2));
            g.DrawLine(p, P(cx + 4, r.Y + 6), P(r.Right - 1, r.Bottom - 2));
            g.DrawEllipse(null, p, P(cx, r.Bottom - 2), r.Width / 2 - 1, 3);
        }
        public static void FxIcon(DrawingContext g, Rect r, Pen p, IBrush b)
        {
            g.DrawRectangle(null, p, r.Deflate(0.5));
            Pal.DrawText(g, "Fx", r.Height * 0.42, b, r);
        }
    }

    // ---------------------------------------------------------------- colour wheel + brightness bar
    class ColorWheel : Control
    {
        public double Hue, Sat, Val = 1;       // 0..1
        public Action<double, double, double> Changed;
        public Action Released;
        WriteableBitmap wheel;
        int wheelD, dragging;   // 0 none, 1 wheel, 2 bar

        double D { get { return Math.Max(40, Math.Min(Bounds.Height - 44, Bounds.Width - 60)); } }
        Rect WheelRect { get { return new Rect(6, 4, D, D); } }
        Rect BarRect { get { var w = WheelRect; return new Rect(w.Right + 18, w.Y + 4, 24, w.Height - 8); } }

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
            InvalidateVisual();
        }

        public void GetRgb(out double r, out double g, out double b)
        {
            float fr, fg, fb;
            Px.Hsv((float)Hue, (float)Sat, (float)Val, out fr, out fg, out fb);
            r = fr; g = fg; b = fb;
        }

        void MakeWheel(int d)
        {
            if (wheel != null && wheelD == d) return;
            wheel?.Dispose();
            wheel = new WriteableBitmap(new PixelSize(d, d), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            wheelD = d;
            using (var fb = wheel.Lock())
            {
                var px = new byte[fb.RowBytes * d];
                double rad = d / 2.0;
                for (int y = 0; y < d; y++)
                    for (int x = 0; x < d; x++)
                    {
                        double dx = x + 0.5 - rad, dy = rad - (y + 0.5), dist = Math.Sqrt(dx * dx + dy * dy) / rad;
                        if (dist > 1.0) continue;
                        double h = Math.Atan2(dy, dx) / (2 * Math.PI); if (h < 0) h += 1;
                        float r, g, b;
                        Px.Hsv((float)h, (float)dist, 1f, out r, out g, out b);
                        double a = dist > 0.985 ? 1 - (dist - 0.985) / 0.015 : 1;
                        int o = y * fb.RowBytes + x * 4;
                        px[o] = (byte)(b * 255 * a); px[o + 1] = (byte)(g * 255 * a); px[o + 2] = (byte)(r * 255 * a); px[o + 3] = (byte)(255 * a);
                    }
                Marshal.Copy(px, 0, fb.Address, px.Length);
            }
        }

        public override void Render(DrawingContext ctx)
        {
            ctx.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
            var w = WheelRect;
            MakeWheel((int)w.Width);
            ctx.DrawImage(wheel, new Rect(0, 0, wheelD, wheelD), new Rect(w.X, w.Y, wheelD, wheelD));
            double ang = Hue * 2 * Math.PI, rr = Sat * w.Width / 2.0;
            double mx = w.X + w.Width / 2.0 + Math.Cos(ang) * rr, my = w.Y + w.Height / 2.0 - Math.Sin(ang) * rr;
            ctx.DrawRectangle(null, new Pen(Brushes.Black), new Rect(mx - 8, my - 8, 16, 16));
            ctx.DrawRectangle(null, new Pen(Brushes.White), new Rect(mx - 7, my - 7, 14, 14));
            var b = BarRect;
            float hr, hg, hb; Px.Hsv((float)Hue, (float)Sat, 1f, out hr, out hg, out hb);
            var lg = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromRgb((byte)(hr * 255), (byte)(hg * 255), (byte)(hb * 255)), 0), new GradientStop(Colors.Black, 1) }
            };
            ctx.FillRectangle(lg, b);
            ctx.DrawRectangle(null, new Pen(Brushes.DimGray), b);
            double by = b.Y + (1 - Val) * b.Height;
            ctx.DrawGeometry(Brushes.White, null, new PolylineGeometry(new[] { new Point(b.X - 7, by - 5), new Point(b.X - 1, by), new Point(b.X - 7, by + 5) }, true));
            ctx.DrawGeometry(Brushes.White, null, new PolylineGeometry(new[] { new Point(b.Right + 7, by - 5), new Point(b.Right + 1, by), new Point(b.Right + 7, by + 5) }, true));
            double r, gg, bb; GetRgb(out r, out gg, out bb);
            var pv = new Rect(10, w.Bottom + 14, 100, 18);
            ctx.FillRectangle(new SolidColorBrush(Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(gg * 255), (byte)Math.Round(bb * 255))), pv);
            ctx.DrawRectangle(null, new Pen(Brushes.DimGray), pv);
            Pal.DrawText(ctx, "R: " + (int)Math.Round(r * 255) + "      G: " + (int)Math.Round(gg * 255) + "      B: " + (int)Math.Round(bb * 255),
                11.5, Pal.B(Pal.Text), new Rect(pv.Right + 24, pv.Y, 260, pv.Height), TextAlignment.Left);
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
                Val = Math.Max(0, Math.Min(1, 1 - (p.Y - b.Y) / b.Height));
            }
            InvalidateVisual();
            if (Changed != null) { double r, g, bl; GetRgb(out r, out g, out bl); Changed(r, g, bl); }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var pt = e.GetCurrentPoint(this);
            if (!pt.Properties.IsLeftButtonPressed) return;
            var w = WheelRect; var b = BarRect;
            double dx = pt.Position.X - (w.X + w.Width / 2.0), dy = pt.Position.Y - (w.Y + w.Height / 2.0);
            if (Math.Sqrt(dx * dx + dy * dy) <= w.Width / 2.0 + 4) dragging = 1;
            else if (b.Inflate(new Thickness(10, 6)).Contains(pt.Position)) dragging = 2;
            else return;
            e.Pointer.Capture(this);
            Pick(pt.Position);
        }
        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (dragging != 0) Pick(e.GetPosition(this)); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (dragging == 0) return;
            dragging = 0; e.Pointer.Capture(null);
            Released?.Invoke();
        }
    }

    // ---------------------------------------------------------------- numbered group grid
    class GroupGrid : Control
    {
        public List<Group> Groups = new List<Group>();
        public Func<List<int>> Selection;
        public Action<Group, bool> GroupClicked;          // group, add-to-selection held
        public Action<int> EmptyClicked;                  // slot number
        public Action<Group> GroupMenu;
        public int Cols = 6;
        int hover = -1;
        const double TileH = 70, Gap = 2;
        static readonly IBrush TileB = Pal.B(Pal.Tile), HoverB = Pal.B(52, 52, 55);
        static readonly Pen Edge = new Pen(Pal.B(44, 44, 48)), SelPen = new Pen(Pal.B(Pal.SelRed), 2);

        public GroupGrid() { Cursor = new Cursor(StandardCursorType.Hand); }

        public int Slots
        {
            get
            {
                int max = Groups.Count == 0 ? 0 : Groups.Max(g => g.Number);
                return Math.Max(4, (max + Cols) / Cols) * Cols;   // always at least one spare row
            }
        }

        public void Number()
        {
            var used = new HashSet<int>(Groups.Where(g => g.Number > 0).Select(g => g.Number));
            int n = 1;
            foreach (var g in Groups.Where(g => g.Number <= 0)) { while (used.Contains(n)) n++; g.Number = n; used.Add(n); }
            InvalidateMeasure(); InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available)
        {
            double w = double.IsInfinity(available.Width) ? 480 : available.Width;
            return new Size(w, (Slots / Cols) * (TileH + Gap));
        }

        Rect SlotRect(int slot)
        {
            int i = slot - 1;
            double tw = (Bounds.Width - (Cols - 1) * Gap) / Cols;
            return new Rect((i % Cols) * (tw + Gap), (i / Cols) * (TileH + Gap), tw, TileH);
        }

        Group At(int slot) { foreach (var g in Groups) if (g.Number == slot) return g; return null; }

        public override void Render(DrawingContext ctx)
        {
            ctx.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
            var selSet = new HashSet<int>(Selection != null ? Selection() : new List<int>());
            for (int s = 1; s <= Slots; s++)
            {
                var r = SlotRect(s);
                var g = At(s);
                bool isSel = g != null && g.Ids.Count > 0 && g.Ids.Count == selSet.Count && g.Ids.All(selSet.Contains);
                if (g != null) ctx.FillRectangle(s == hover ? HoverB : TileB, r);
                ctx.DrawRectangle(null, Edge, r.Deflate(0.5));
                double strip = 13;
                IBrush num = Pal.B(Pal.Dim);
                if (g != null && g.Color != 0)
                {
                    var c = Pal.FromArgb(g.Color);
                    ctx.FillRectangle(new SolidColorBrush(c), new Rect(r.X, r.Y, r.Width, strip));
                    num = c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 140 ? Brushes.Black : Brushes.White;
                }
                else if (g != null) num = Pal.B(Pal.Text);
                Pal.DrawText(ctx, s.ToString(), 9.5, num, new Rect(r.X + 2, r.Y, r.Width, strip), TextAlignment.Left);
                if (g != null)
                    Pal.DrawText(ctx, g.Name, 11.5, Pal.B(Pal.Text), new Rect(r.X + 3, r.Y + strip, r.Width - 6, r.Height - strip - 2), wrap: true);
                if (isSel) ctx.DrawRectangle(null, SelPen, r.Deflate(2));
            }
        }

        int Hit(Point p) { for (int s = 1; s <= Slots; s++) if (SlotRect(s).Contains(p)) return s; return -1; }

        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); int h = Hit(e.GetPosition(this)); if (h != hover) { hover = h; InvalidateVisual(); } }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); hover = -1; InvalidateVisual(); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            int s = Hit(e.GetPosition(this));
            if (s < 0) return;
            var g = At(s);
            if (e.InitialPressMouseButton == MouseButton.Right) { if (g != null) GroupMenu?.Invoke(g); return; }
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            if (g != null) GroupClicked?.Invoke(g, (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0);
            else EmptyClicked?.Invoke(s);
            InvalidateVisual();
        }
    }

    // ---------------------------------------------------------------- pan/tilt pad
    class XYPad : Control
    {
        public double X = 0.5, Y = 0.5;
        public event Action<double, double> Moved;
        public event Action Released;
        bool down;

        public XYPad() { Cursor = new Cursor(StandardCursorType.Cross); }

        public override void Render(DrawingContext ctx)
        {
            var b = new Rect(Bounds.Size);
            ctx.FillRectangle(Pal.B(Pal.Input), b);
            var p = new Pen(Pal.B(Pal.Border));
            ctx.DrawRectangle(null, p, b.Deflate(0.5));
            ctx.DrawLine(p, new Point(b.Width / 2, 0), new Point(b.Width / 2, b.Height));
            ctx.DrawLine(p, new Point(0, b.Height / 2), new Point(b.Width, b.Height / 2));
            double x = X * (b.Width - 1), y = Y * (b.Height - 1);
            var cp = new Pen(new SolidColorBrush(Pal.SelRed, 0.5));
            ctx.DrawLine(cp, new Point(x, 0), new Point(x, b.Height)); ctx.DrawLine(cp, new Point(0, y), new Point(b.Width, y));
            ctx.DrawEllipse(Pal.B(Pal.SelRed), null, new Point(x, y), 7, 7);
            Pal.DrawText(ctx, "Pan " + Math.Round(X * 100) + "%  Tilt " + Math.Round(Y * 100) + "%", 11, Pal.B(Pal.Dim), new Rect(4, 4, b.Width - 8, 16), TextAlignment.Left);
        }

        void Upd(Point p)
        {
            X = Math.Max(0, Math.Min(1, p.X / (Bounds.Width - 1)));
            Y = Math.Max(0, Math.Min(1, p.Y / (Bounds.Height - 1)));
            InvalidateVisual();
            Moved?.Invoke(X, Y);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            down = true; e.Pointer.Capture(this); Upd(e.GetPosition(this));
        }
        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (down) Upd(e.GetPosition(this)); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!down) return;
            down = false; e.Pointer.Capture(null);
            Released?.Invoke();
        }
    }
}
