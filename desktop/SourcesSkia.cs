using System;
using System.Collections.Generic;
using SkiaSharp;

// Image, text and screen sources for the cross-platform build, drawn with SkiaSharp
// (the Windows Forms build uses SourcesGdi.cs with System.Drawing instead).
namespace Beamline
{
    static partial class Px
    {
        public static SKRect FitRect(int sw, int sh, int w, int h, FitMode fit)
        {
            if (fit == FitMode.Stretch || sw <= 0 || sh <= 0) return new SKRect(0, 0, w, h);
            double sx = (double)w / sw, sy = (double)h / sh;
            double sc = fit == FitMode.Fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
            float dw = (float)Math.Round(sw * sc), dh = (float)Math.Round(sh * sc);
            float x = (w - dw) / 2, y = (h - dh) / 2;
            return new SKRect(x, y, x + dw, y + dh);
        }

        // draw src into a w x h black frame using the fit mode, then convert to floats
        public static void SkToBuf(SKBitmap src, int w, int h, FitMode fit, float[] buf)
        {
            using (var dst = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul)))
            {
                using (var c = new SKCanvas(dst))
                using (var p = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true })
                {
                    c.Clear(SKColors.Black);
                    c.DrawBitmap(src, FitRect(src.Width, src.Height, w, h, fit), p);
                }
                ReadRgb(dst, buf);
            }
        }

        public static void ReadRgb(SKBitmap bmp, float[] buf)
        {
            const float k = 1f / 255f;
            int w = bmp.Width, h = bmp.Height, o = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    if (o + 2 >= buf.Length) return;
                    buf[o++] = c.Red * k; buf[o++] = c.Green * k; buf[o++] = c.Blue * k;
                }
        }
    }

    // ---------------------------------------------------------------- Screen capture
    // Not drawn directly on macOS: macOS lists each display as a camera ("Capture screen 0"),
    // so a Camera layer does screen capture there.
    public class ScreenSource : ISource
    {
        public string Status
        {
            get
            {
                return Os.IsMac ? "On a Mac, use a Camera layer and pick \"Capture screen 0\" (needs FFmpeg and Screen Recording permission)."
                                : "Screen capture isn't available in this build yet.";
            }
        }
        public void Render(float[] buf, int w, int h, LayerSettings s, double dt) { Array.Clear(buf, 0, buf.Length); }
        public void Dispose() { }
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
                using (var codec = SKCodec.Create(path))
                {
                    if (codec == null) { status = "Can't open image: unsupported format"; return; }
                    var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
                    int count = Math.Max(1, codec.FrameCount);
                    var fi = codec.FrameInfo;
                    using (var bmp = new SKBitmap(info))
                        for (int i = 0; i < count; i++)
                        {
                            // decode on top of the previous frame so partial GIF frames composite correctly
                            var opts = new SKCodecOptions(i, i > 0 ? i - 1 : -1);
                            codec.GetPixels(info, bmp.GetPixels(), opts);
                            var buf = new float[w * h * 3];
                            Px.SkToBuf(bmp, w, h, fit, buf);
                            frames.Add(buf);
                            double d = fi != null && i < fi.Length ? fi[i].Duration / 1000.0 : 0.1;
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
            int startX = w - offs;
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
            using (var paint = new SKPaint())
            {
                paint.Typeface = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
                paint.TextSize = px;
                paint.IsAntialias = px >= 14;
                paint.Color = SKColors.White;
                var m = paint.FontMetrics;
                tw = Math.Max(1, (int)Math.Ceiling(paint.MeasureText(text)) + 2);
                th = Math.Max(1, (int)Math.Ceiling(m.Descent - m.Ascent));
                using (var bmp = new SKBitmap(new SKImageInfo(tw, th, SKColorType.Rgba8888, SKAlphaType.Premul)))
                {
                    using (var c = new SKCanvas(bmp))
                    {
                        c.Clear(SKColors.Black);
                        c.DrawText(text, 0, -m.Ascent, paint);
                    }
                    var f = new float[tw * th * 3];
                    Px.ReadRgb(bmp, f);
                    tbuf = new float[tw * th];
                    for (int i = 0; i < tbuf.Length; i++) tbuf[i] = f[i * 3];
                }
            }
        }

        public void Dispose() { }
    }
}
