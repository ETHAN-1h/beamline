using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace LumaGrid
{
    // A source fills buf (w*h*3 floats, 0..1, row-major RGB) every frame.
    public interface ISource : IDisposable
    {
        void Render(float[] buf, int w, int h, LayerSettings s, double dt);
        string Status { get; }
    }

    static class Px
    {
        public static void Rgb(int argb, out float r, out float g, out float b)
        {
            r = ((argb >> 16) & 255) / 255f; g = ((argb >> 8) & 255) / 255f; b = (argb & 255) / 255f;
        }

        public static void Hsv(float h, float s, float v, out float r, out float g, out float b)
        {
            h = h - (float)Math.Floor(h);
            float f = h * 6f; int i = (int)f; float t = f - i;
            float p = v * (1 - s), q = v * (1 - s * t), u = v * (1 - s * (1 - t));
            switch (i % 6)
            {
                case 0: r = v; g = u; b = p; break;
                case 1: r = q; g = v; b = p; break;
                case 2: r = p; g = v; b = u; break;
                case 3: r = p; g = q; b = v; break;
                case 4: r = u; g = p; b = v; break;
                default: r = v; g = p; b = q; break;
            }
        }

        public static float Frac(double v) { return (float)(v - Math.Floor(v)); }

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

    // ---------------------------------------------------------------- Effects
    public class EffectSource : ISource
    {
        public static readonly string[] Names = {
            "Rainbow", "Plasma", "Gradient", "Bars", "Rings", "Spiral", "Scanner",
            "Clouds", "Checker", "Sparkle", "Fire", "Rain", "Breathe", "Strobe", "Solid"
        };

        readonly Random rnd = new Random();
        float[] state;       // sparkle brightness / fire heat
        List<float[]> drops; // rain: x, y, speed, length
        double fireAcc;

        public string Status { get { return ""; } }

        public void Render(float[] buf, int w, int h, LayerSettings s, double dt)
        {
            float r1, g1, b1, r2, g2, b2;
            Px.Rgb(s.Color1, out r1, out g1, out b1);
            Px.Rgb(s.Color2, out r2, out g2, out b2);
            double ph = s.Phase;
            float size = Math.Max(1, s.Size) / 50f;          // 1.0 = default scale
            double ang = s.Angle * Math.PI / 180.0;
            float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
            int m = Math.Max(w, h);
            string fx = s.Effect ?? "";

            if (fx == "Sparkle") { Sparkle(buf, w, h, s, dt, r1, g1, b1, r2, g2, b2); return; }
            if (fx == "Fire") { Fire(buf, w, h, s, dt); return; }
            if (fx == "Rain") { Rain(buf, w, h, s, dt, r1, g1, b1, r2, g2, b2); return; }

            int o = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    // aspect-correct coordinates centred on the matrix, range about -0.5..0.5
                    float X = (x + 0.5f - w * 0.5f) / m, Y = (y + 0.5f - h * 0.5f) / m;
                    float proj = X * ca + Y * sa;
                    float r, g, b, t;
                    switch (fx)
                    {
                        case "Rainbow":
                            Px.Hsv((float)(proj / size - ph * 0.25), 1, 1, out r, out g, out b); break;
                        case "Plasma":
                            {
                                float k = 10f / size;
                                double v = Math.Sin(X * k + ph) + Math.Sin((Y * k + ph) * 0.8)
                                         + Math.Sin((X + Y) * k * 0.7 + ph * 1.3)
                                         + Math.Sin(Math.Sqrt(X * X + Y * Y) * k * 1.2 - ph * 1.5);
                                Px.Hsv((float)(v / 8 + ph * 0.05), 1, 1, out r, out g, out b); break;
                            }
                        case "Gradient":
                            t = Px.Frac(proj / size - ph * 0.25); t = 1 - Math.Abs(2 * t - 1);
                            r = r1 + (r2 - r1) * t; g = g1 + (g2 - g1) * t; b = b1 + (b2 - b1) * t; break;
                        case "Bars":
                            t = Px.Frac(proj / size * 4 - ph * 0.5);
                            if (t < 0.5f) { r = r1; g = g1; b = b1; } else { r = r2; g = g2; b = b2; }
                            break;
                        case "Rings":
                            {
                                float d = (float)Math.Sqrt(X * X + Y * Y);
                                t = Px.Frac(d / size * 3 - ph * 0.5);
                                float p = (float)Math.Pow(1 - t, 3);
                                r = r2 + (r1 - r2) * p; g = g2 + (g1 - g2) * p; b = b2 + (b1 - b2) * p; break;
                            }
                        case "Spiral":
                            {
                                float d = (float)Math.Sqrt(X * X + Y * Y);
                                double a = Math.Atan2(Y, X) / (2 * Math.PI);
                                Px.Hsv((float)(a * 2 + d * 3 / size - ph * 0.3), 1, 1, out r, out g, out b); break;
                            }
                        case "Scanner":
                            {
                                double pos = Math.Sin(ph * 1.5) * 0.5;      // -0.5..0.5 sweep
                                float d = (float)Math.Abs(proj - pos);
                                float wdt = 0.04f * size;
                                float p = Math.Max(0, 1 - d / wdt);
                                r = r2 + (r1 - r2) * p; g = g2 + (g1 - g2) * p; b = b2 + (b1 - b2) * p; break;
                            }
                        case "Clouds":
                            t = Noise(X * 6 / size + (float)ph * 0.3f, Y * 6 / size - (float)ph * 0.2f) * 0.65f
                              + Noise(X * 13 / size - (float)ph * 0.5f, Y * 13 / size + 40) * 0.35f;
                            t = Math.Max(0, Math.Min(1, (t - 0.2f) * 1.6f));
                            r = r2 + (r1 - r2) * t; g = g2 + (g1 - g2) * t; b = b2 + (b1 - b2) * t; break;
                        case "Checker":
                            {
                                int cell = Math.Max(1, (int)(s.Size / 10.0 + 0.5));
                                int off = (int)Math.Floor(ph * 4);
                                bool on = (((x + off) / cell) + (y / cell)) % 2 == 0;
                                if (on) { r = r1; g = g1; b = b1; } else { r = r2; g = g2; b = b2; }
                                break;
                            }
                        case "Breathe":
                            t = (float)(0.5 - 0.5 * Math.Cos(ph * Math.PI));
                            r = r1 * t; g = g1 * t; b = b1 * t; break;
                        case "Strobe":
                            t = Px.Frac(ph * 4);
                            if (t < Math.Max(0.02f, s.Size / 200f)) { r = r1; g = g1; b = b1; } else { r = g = b = 0; }
                            break;
                        default: // Solid
                            r = r1; g = g1; b = b1; break;
                    }
                    buf[o++] = r; buf[o++] = g; buf[o++] = b;
                }
            }
        }

        float[] Ensure(int n)
        {
            if (state == null || state.Length != n) state = new float[n];
            return state;
        }

        void Sparkle(float[] buf, int w, int h, LayerSettings s, double dt, float r1, float g1, float b1, float r2, float g2, float b2)
        {
            int n = w * h;
            float[] st = Ensure(n);
            double spd = Math.Max(0.05, s.Speed);
            float decay = (float)Math.Exp(-dt * 4 * spd);
            double spawn = n * (s.Size / 100.0) * 0.5 * dt * spd;
            int count = (int)spawn + (rnd.NextDouble() < spawn - Math.Floor(spawn) ? 1 : 0);
            for (int i = 0; i < n; i++) st[i] *= decay;
            for (int i = 0; i < count; i++) st[rnd.Next(n)] = 1f;
            for (int i = 0, o = 0; i < n; i++)
            {
                float t = st[i];
                buf[o++] = r2 * 0.15f + (r1 - r2 * 0.15f) * t;
                buf[o++] = g2 * 0.15f + (g1 - g2 * 0.15f) * t;
                buf[o++] = b2 * 0.15f + (b1 - b2 * 0.15f) * t;
            }
        }

        void Fire(float[] buf, int w, int h, LayerSettings s, double dt)
        {
            float[] heat = Ensure(w * h);
            fireAcc += dt * 50 * Math.Max(0.05, s.Speed);
            int steps = Math.Min(8, (int)fireAcc);
            fireAcc -= steps;
            float cool = 0.6f / h * (100 - s.Size + 20) / 50f;
            for (int k = 0; k < steps; k++)
            {
                for (int y = 0; y < h - 1; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int xl = Math.Max(0, x - 1), xr = Math.Min(w - 1, x + 1);
                        int y2 = Math.Min(h - 1, y + 2);
                        float v = (heat[(y + 1) * w + xl] + heat[(y + 1) * w + x] + heat[(y + 1) * w + xr] + heat[y2 * w + x]) * 0.25f;
                        v -= cool * (float)rnd.NextDouble();
                        heat[y * w + x] = v < 0 ? 0 : v;
                    }
                for (int x = 0; x < w; x++)
                    heat[(h - 1) * w + x] = rnd.NextDouble() < 0.6 ? 0.7f + 0.3f * (float)rnd.NextDouble() : 0.2f * (float)rnd.NextDouble();
            }
            for (int i = 0, o = 0; i < w * h; i++)
            {
                float t = heat[i] * 3f;
                buf[o++] = Math.Min(1, t);
                buf[o++] = Math.Max(0, Math.Min(1, t - 1f));
                buf[o++] = Math.Max(0, Math.Min(1, t - 2f));
            }
        }

        void Rain(float[] buf, int w, int h, LayerSettings s, double dt, float r1, float g1, float b1, float r2, float g2, float b2)
        {
            if (drops == null) drops = new List<float[]>();
            double spd = Math.Max(0.05, s.Speed);
            double spawn = w * (s.Size / 100.0) * 1.5 * dt * spd;
            int count = (int)spawn + (rnd.NextDouble() < spawn - Math.Floor(spawn) ? 1 : 0);
            for (int i = 0; i < count; i++)
                drops.Add(new float[] { rnd.Next(w), -1, (float)(h * (0.6 + rnd.NextDouble() * 0.8)), 2 + rnd.Next(Math.Max(2, h / 3)) });
            for (int i = 0, o = 0; i < w * h; i++) { buf[o++] = r2 * 0.1f; buf[o++] = g2 * 0.1f; buf[o++] = b2 * 0.1f; }
            for (int d = drops.Count - 1; d >= 0; d--)
            {
                float[] dr = drops[d];
                dr[1] += (float)(dr[2] * dt * spd);
                if (dr[1] - dr[3] > h) { drops.RemoveAt(d); continue; }
                int x = (int)dr[0];
                for (int k = 0; k < (int)dr[3]; k++)
                {
                    int y = (int)dr[1] - k;
                    if (y < 0 || y >= h) continue;
                    float t = 1 - k / dr[3];
                    int o = (y * w + x) * 3;
                    buf[o] = Math.Max(buf[o], r1 * t); buf[o + 1] = Math.Max(buf[o + 1], g1 * t); buf[o + 2] = Math.Max(buf[o + 2], b1 * t);
                }
            }
        }

        static float Hash(int x, int y)
        {
            unchecked
            {
                int n = x * 374761393 + y * 668265263;
                n = (n ^ (n >> 13)) * 1274126177;
                return ((n ^ (n >> 16)) & 0xFFFF) / 65535f;
            }
        }

        static float Noise(float x, float y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        public void Dispose() { }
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

    // ---------------------------------------------------------------- Video file / camera via FFmpeg
    public class FfmpegSource : ISource
    {
        Process proc;
        Thread reader;
        volatile bool stop;
        readonly object lk = new object();
        byte[] latest;
        bool hasFrame;
        readonly int w, h;
        string status = "Starting…";
        public string Status { get { return status; } }

        public static FfmpegSource OpenFile(string ffmpeg, string path, int w, int h, FitMode fit)
        {
            if (!File.Exists(path)) return new FfmpegSource("File not found");
            return new FfmpegSource(ffmpeg, "-re -stream_loop -1 -i \"" + path + "\"", w, h, fit);
        }

        public static FfmpegSource OpenCamera(string ffmpeg, string device, int w, int h, FitMode fit)
        {
            if (string.IsNullOrEmpty(device)) return new FfmpegSource("No camera selected");
            return new FfmpegSource(ffmpeg, "-f dshow -rtbufsize 64M -i video=\"" + device + "\"", w, h, fit);
        }

        FfmpegSource(string error) { status = error; }

        FfmpegSource(string ffmpeg, string input, int w, int h, FitMode fit)
        {
            this.w = w; this.h = h;
            string vf;
            if (fit == FitMode.Stretch) vf = "scale=" + w + ":" + h + ":flags=area";
            else if (fit == FitMode.Fill) vf = "scale=" + w + ":" + h + ":force_original_aspect_ratio=increase:flags=area,crop=" + w + ":" + h;
            else vf = "scale=" + w + ":" + h + ":force_original_aspect_ratio=decrease:flags=area,pad=" + w + ":" + h + ":(ow-iw)/2:(oh-ih)/2";
            var psi = new ProcessStartInfo(ffmpeg,
                "-hide_banner -loglevel error " + input + " -an -vf \"" + vf + "\" -f rawvideo -pix_fmt rgb24 -");
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            try
            {
                proc = Process.Start(psi);
                proc.ErrorDataReceived += (o, e) => { if (!string.IsNullOrEmpty(e.Data)) status = e.Data; };
                proc.BeginErrorReadLine();
                reader = new Thread(ReadLoop);
                reader.IsBackground = true;
                reader.Start();
            }
            catch (Exception ex) { status = "FFmpeg failed: " + ex.Message; }
        }

        void ReadLoop()
        {
            int size = w * h * 3;
            var frame = new byte[size];
            var stream = proc.StandardOutput.BaseStream;
            try
            {
                while (!stop)
                {
                    int got = 0;
                    while (got < size)
                    {
                        int n = stream.Read(frame, got, size - got);
                        if (n <= 0) { if (!stop && status == "Playing") status = "Stream ended"; return; }
                        got += n;
                    }
                    lock (lk)
                    {
                        if (latest == null) latest = new byte[size];
                        Buffer.BlockCopy(frame, 0, latest, 0, size);
                        hasFrame = true;
                    }
                    status = "Playing";
                }
            }
            catch { }
        }

        public void Render(float[] buf, int bw, int bh, LayerSettings s, double dt)
        {
            lock (lk)
            {
                if (!hasFrame || latest == null || latest.Length != buf.Length) { Array.Clear(buf, 0, buf.Length); return; }
                const float k = 1f / 255f;
                for (int i = 0; i < buf.Length; i++) buf[i] = latest[i] * k;
            }
        }

        public void Dispose()
        {
            stop = true;
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch { }
            try { if (proc != null) proc.Dispose(); } catch { }
        }

        // ---- helpers
        public static string Find(string configured)
        {
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;
            var cands = new List<string>();
            cands.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe"));
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (dir.Trim().Length > 0) { try { cands.Add(Path.Combine(dir.Trim(), "ffmpeg.exe")); } catch { } }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            cands.Add(Path.Combine(local, @"Microsoft\WinGet\Links\ffmpeg.exe"));
            try
            {
                string pk = Path.Combine(local, @"Microsoft\WinGet\Packages");
                if (Directory.Exists(pk))
                    foreach (string d in Directory.GetDirectories(pk, "*FFmpeg*"))
                        foreach (string f in Directory.GetFiles(d, "ffmpeg.exe", SearchOption.AllDirectories)) cands.Add(f);
            }
            catch { }
            cands.Add(@"C:\ffmpeg\bin\ffmpeg.exe");
            cands.Add(@"C:\Program Files\ffmpeg\bin\ffmpeg.exe");
            foreach (string c in cands) if (File.Exists(c)) return c;
            return null;
        }

        public static List<string> ListCameras(string ffmpeg)
        {
            var list = new List<string>();
            var psi = new ProcessStartInfo(ffmpeg, "-hide_banner -list_devices true -f dshow -i dummy");
            psi.UseShellExecute = false; psi.RedirectStandardError = true; psi.CreateNoWindow = true;
            using (var p = Process.Start(psi))
            {
                string all = p.StandardError.ReadToEnd();
                p.WaitForExit(5000);
                bool videoSection = false;
                foreach (string line in all.Split('\n'))
                {
                    if (line.Contains("DirectShow video devices")) { videoSection = true; continue; }
                    if (line.Contains("DirectShow audio devices")) { videoSection = false; continue; }
                    if (line.Contains("Alternative name")) continue;
                    var m = Regex.Match(line, "\"([^\"]+)\"(\\s*\\((video|audio|none)\\))?");
                    if (!m.Success) continue;
                    string kind = m.Groups[3].Value;
                    if (kind == "video" || (kind == "" && videoSection))
                        if (!list.Contains(m.Groups[1].Value)) list.Add(m.Groups[1].Value);
                }
            }
            return list;
        }
    }
}
