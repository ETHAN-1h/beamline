using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

// Image, text and screen-capture sources drawn with Windows GDI+ (System.Drawing).
// Windows build only: the macOS build has its own versions of these classes in mac/SourcesSkia.cs.
namespace Beamline
{
    static partial class Px
    {
        // Draws img into a w x h bitmap according to fit mode, and converts to floats.
        public static void ImageToBuf(Image img, Rectangle src, int w, int h, FitMode fit, Bitmap scratch, float[] buf)
        {
            using (var g = Graphics.FromImage(scratch))
            {
                g.Clear(Color.Black);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.CompositingMode = CompositingMode.SourceCopy;
                Rectangle dst = FitRect(src.Width, src.Height, w, h, fit);
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(img, dst, src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            BitmapToBuf(scratch, buf);
        }

        public static Rectangle FitRect(int sw, int sh, int w, int h, FitMode fit)
        {
            if (fit == FitMode.Stretch || sw <= 0 || sh <= 0) return new Rectangle(0, 0, w, h);
            double sx = (double)w / sw, sy = (double)h / sh;
            double sc = fit == FitMode.Fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
            int dw = (int)Math.Round(sw * sc), dh = (int)Math.Round(sh * sc);
            return new Rectangle((w - dw) / 2, (h - dh) / 2, dw, dh);
        }

        static byte[] tmp = new byte[0];
        public static void BitmapToBuf(Bitmap bmp, float[] buf)
        {
            int w = bmp.Width, h = bmp.Height;
            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int n = bd.Stride * h;
                byte[] t = new byte[n];
                Marshal.Copy(bd.Scan0, t, 0, n);
                const float k = 1f / 255f;
                for (int y = 0; y < h; y++)
                {
                    int row = y * bd.Stride, o = y * w * 3;
                    for (int x = 0; x < w; x++)
                    {
                        int i = row + x * 4;
                        buf[o++] = t[i + 2] * k; buf[o++] = t[i + 1] * k; buf[o++] = t[i] * k;
                    }
                }
            }
            finally { bmp.UnlockBits(bd); }
        }
    }

    // ---------------------------------------------------------------- Screen capture
    public class ScreenSource : ISource
    {
        Bitmap cap, small;
        string status = "";
        public string Status { get { return status; } }

        public void Render(float[] buf, int w, int h, LayerSettings s, double dt)
        {
            int rw = Math.Max(1, s.RegionW), rh = Math.Max(1, s.RegionH);
            if (cap == null || cap.Width != rw || cap.Height != rh)
            {
                if (cap != null) cap.Dispose();
                cap = new Bitmap(rw, rh, PixelFormat.Format32bppArgb);
            }
            if (small == null || small.Width != w || small.Height != h)
            {
                if (small != null) small.Dispose();
                small = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            }
            try
            {
                using (var g = Graphics.FromImage(cap))
                    g.CopyFromScreen(s.RegionX, s.RegionY, 0, 0, new Size(rw, rh), CopyPixelOperation.SourceCopy);
                status = "";
            }
            catch (Exception ex) { status = "Capture failed: " + ex.Message; }
            Px.ImageToBuf(cap, new Rectangle(0, 0, rw, rh), w, h, s.Fit, small, buf);
        }

        public void Dispose()
        {
            if (cap != null) cap.Dispose();
            if (small != null) small.Dispose();
        }
    }

    // ---------------------------------------------------------------- Images and animated GIFs
    public class ImageSource : ISource
    {
        readonly List<float[]> frames = new List<float[]>();
        readonly List<double> delays = new List<double>();
        double t; int cur;
        string status = "";
        public string Status { get { return status; } }

        public ImageSource(string path, int w, int h, FitMode fit)
        {
            try
            {
                using (var img = Image.FromFile(path))
                using (var scratch = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    int count = 1;
                    try { count = img.GetFrameCount(FrameDimension.Time); } catch { }
                    byte[] delayBytes = null;
                    try { delayBytes = img.GetPropertyItem(0x5100).Value; } catch { }
                    for (int i = 0; i < count; i++)
                    {
                        if (count > 1) img.SelectActiveFrame(FrameDimension.Time, i);
                        var buf = new float[w * h * 3];
                        Px.ImageToBuf(img, new Rectangle(0, 0, img.Width, img.Height), w, h, fit, scratch, buf);
                        frames.Add(buf);
                        double d = 0.1;
                        if (delayBytes != null && delayBytes.Length >= (i + 1) * 4)
                            d = BitConverter.ToInt32(delayBytes, i * 4) / 100.0;
                        delays.Add(d < 0.02 ? 0.1 : d);
                    }
                }
            }
            catch (Exception ex) { status = "Can't open image: " + ex.Message; }
        }

        public void Render(float[] buf, int w, int h, LayerSettings s, double dt)
        {
            if (frames.Count == 0) { Array.Clear(buf, 0, buf.Length); return; }
            if (frames.Count > 1)
            {
                t += dt * s.Speed;
                while (t >= delays[cur]) { t -= delays[cur]; cur = (cur + 1) % frames.Count; }
            }
            float[] f = frames[cur];
            if (f.Length == buf.Length) Buffer.BlockCopy(f, 0, buf, 0, f.Length * 4);
        }

        public void Dispose() { }
    }

    // ---------------------------------------------------------------- Scrolling text
    public class TextSource : ISource
    {
        string key;
        float[] tbuf; int tw, th;
        public string Status { get { return ""; } }

        public void Render(float[] buf, int w, int h, LayerSettings s, double dt)
        {
            string k = s.Text + "|" + s.Size + "|" + w + "x" + h;
            if (k != key) { Build(s, w, h); key = k; }
            float r1, g1, b1, r2, g2, b2;
            Px.Rgb(s.Color1, out r1, out g1, out b1);
            Px.Rgb(s.Color2, out r2, out g2, out b2);
            int span = tw + w;
            int offs = (int)Math.Floor(s.Phase * 12) % span;
            if (offs < 0) offs += span;
            int startX = w - offs;          // where text column 0 lands
            int yOff = (h - th) / 2;
            for (int y = 0, o = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float a = 0;
                    int tx = x - startX, ty = y - yOff;
                    if (tx >= 0 && tx < tw && ty >= 0 && ty < th) a = tbuf[ty * tw + tx];
                    buf[o++] = r2 + (r1 - r2) * a; buf[o++] = g2 + (g1 - g2) * a; buf[o++] = b2 + (b1 - b2) * a;
                }
        }

        void Build(LayerSettings s, int w, int h)
        {
            string text = string.IsNullOrEmpty(s.Text) ? " " : s.Text;
            float px = Math.Max(5f, h * 0.9f * s.Size / 50f);
            using (var font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                Size sz;
                using (var b0 = new Bitmap(1, 1))
                using (var g0 = Graphics.FromImage(b0))
                    sz = Size.Ceiling(g0.MeasureString(text, font, 100000, StringFormat.GenericTypographic));
                tw = Math.Max(1, sz.Width + 2); th = Math.Max(1, sz.Height);
                using (var bmp = new Bitmap(tw, th, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Black);
                        g.TextRenderingHint = px < 14 ? TextRenderingHint.SingleBitPerPixelGridFit : TextRenderingHint.AntiAliasGridFit;
                        g.DrawString(text, font, Brushes.White, 0, 0, StringFormat.GenericTypographic);
                    }
                    var f = new float[tw * th * 3];
                    Px.BitmapToBuf(bmp, f);
                    tbuf = new float[tw * th];
                    for (int i = 0; i < tbuf.Length; i++) tbuf[i] = f[i * 3];
                }
            }
        }

        public void Dispose() { }
    }
}
