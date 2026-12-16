using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Beamline
{
    // Renders layers at matrix resolution, mixes cues, maps pixels to the wiring and sends them out.
    public class Engine : IDisposable
    {
        public const int LayerCount = 4;

        public readonly object Sync = new object();
        PatchSettings patch;
        List<LayerSettings> live, pendingLive, fadeOut;
        double pendingFade = -1, fadePos, fadeDur;

        public volatile int Master = 100;
        public volatile bool Blackout;
        public volatile bool OutputEnabled = true;
        public volatile TestPattern Test = TestPattern.Off;
        public string FfmpegPath;

        readonly Dictionary<string, ISource> sources = new Dictionary<string, ISource>();
        readonly HashSet<string> used = new HashSet<string>();
        public readonly string[] LayerStatus = new string[LayerCount];

        int bw = -1, bh = -1;
        string mapKey;
        float[] comp, compB, tmp;
        int[] map;               // pixel index (wire order) -> xy index
        byte[] outData;
        byte[] gammaLut = new byte[256];
        double gammaFor = -1;

        readonly object previewLock = new object();
        byte[] preview = new byte[0];
        int previewW, previewH;

        readonly Output output = new Output();
        Thread thread;
        volatile bool running;
        double testClock;

        public double Fps;
        public string OutputStatus { get { return output.LastError; } }
        public long PacketsSent { get { return output.PacketsSent; } }

        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        public readonly Rig Rig;
        readonly Dictionary<int, byte[]> universes = new Dictionary<int, byte[]>();
        public int UniversesSent;
        readonly object dmxLock = new object();

        public Engine(PatchSettings p, List<LayerSettings> layers, Rig rig)
        {
            patch = p.Clone(); patch.Sanitize();
            live = layers;
            Rig = rig;
        }

        public void Start()
        {
            if (Os.IsWindows) timeBeginPeriod(1);   // 1 ms timer resolution (macOS timers are already fine)
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Name = "Beamline engine";
            thread.Start();
        }

        public void SetPatch(PatchSettings p)
        {
            var c = p.Clone(); c.Sanitize();
            lock (Sync) patch = c;
        }

        public PatchSettings Patch { get { lock (Sync) return patch.Clone(); } }

        // Switch to a new set of layers, crossfading over fade seconds.
        public void Go(List<LayerSettings> layers, double fade)
        {
            lock (Sync) { pendingLive = layers; pendingFade = fade; }
        }

        public byte[] GetPreview(out int w, out int h)
        {
            lock (previewLock)
            {
                w = previewW; h = previewH;
                return (byte[])preview.Clone();
            }
        }

        void Loop()
        {
            var sw = Stopwatch.StartNew();
            double last = sw.Elapsed.TotalSeconds, next = last, fpsT = last;
            int frames = 0;
            while (running)
            {
                PatchSettings p;
                List<LayerSettings> cur, old;
                lock (Sync)
                {
                    p = patch;
                    if (pendingLive != null)
                    {
                        fadeOut = pendingFade > 0.001 ? live : null;
                        live = pendingLive; pendingLive = null;
                        fadeDur = pendingFade; fadePos = 0;
                    }
                    cur = live; old = fadeOut;
                }
                double now = sw.Elapsed.TotalSeconds;
                double dt = Math.Min(0.1, now - last);
                last = now;

                try { Frame(p, cur, old, dt); }
                catch (Exception ex) { Debug.WriteLine(ex); }

                frames++;
                if (now - fpsT >= 1.0) { Fps = frames / (now - fpsT); frames = 0; fpsT = now; }

                double period = 1.0 / p.Fps;
                next += period;
                now = sw.Elapsed.TotalSeconds;
                if (next < now - period) next = now;
                int ms = (int)((next - now) * 1000);
                if (ms > 0) Thread.Sleep(ms); else Thread.Sleep(0);
            }
        }

        void Frame(PatchSettings p, List<LayerSettings> cur, List<LayerSettings> old, double dt)
        {
            int w = p.Width, h = p.Height, n = w * h;
            if (w != bw || h != bh)
            {
                bw = w; bh = h;
                comp = new float[n * 3]; compB = new float[n * 3]; tmp = new float[n * 3];
                outData = new byte[n * 3];
            }
            string mk = w + "|" + h + "|" + p.PanelsX + "|" + p.PanelsY + "|" + p.Wiring + "|" + p.StartCorner + "|" + p.Serpentine;
            if (mk != mapKey) { map = BuildMap(p); mapKey = mk; }
            if (p.Gamma != gammaFor)
            {
                for (int i = 0; i < 256; i++) gammaLut[i] = (byte)Math.Round(255 * Math.Pow(i / 255.0, p.Gamma));
                gammaFor = p.Gamma;
            }

            used.Clear();
            RenderScene(cur, comp, w, h, dt, true);
            if (old != null)
            {
                fadePos += dt;
                double a = fadeDur > 0 ? fadePos / fadeDur : 1;
                if (a >= 1) { lock (Sync) { if (fadeOut == old) fadeOut = null; } }
                else
                {
                    RenderScene(old, compB, w, h, dt, false);
                    float fa = (float)a, fb = 1 - fa;
                    for (int i = 0; i < comp.Length; i++) comp[i] = comp[i] * fa + compB[i] * fb;
                }
            }
            // close sources nobody uses any more
            if (sources.Count > used.Count)
            {
                var dead = new List<string>();
                foreach (var k in sources.Keys) if (!used.Contains(k)) dead.Add(k);
                foreach (var k in dead) { try { sources[k].Dispose(); } catch { } sources.Remove(k); }
            }

            float mul = Blackout ? 0f : Master / 100f;
            if (Test != TestPattern.Off) { testClock += dt; ApplyTest(p, comp, n); mul = 1f; }
            else testClock = 0;

            // preview (xy order) and output (wire order)
            lock (previewLock)
            {
                if (preview.Length != n * 3) preview = new byte[n * 3];
                previewW = w; previewH = h;
                for (int i = 0; i < n * 3; i++)
                {
                    float v = comp[i] * mul;
                    preview[i] = (byte)(v <= 0 ? 0 : v >= 1 ? 255 : v * 255 + 0.5f);
                }
                int r, g, b;
                Order(p.Order, out r, out g, out b);
                for (int k = 0; k < n; k++)
                {
                    int s = map[k] * 3, d = k * 3;
                    outData[d + r] = gammaLut[preview[s]];
                    outData[d + g] = gammaLut[preview[s + 1]];
                    outData[d + b] = gammaLut[preview[s + 2]];
                }
            }

            // ---- assemble DMX universes: matrix first, then fixtures on top
            lock (dmxLock) {
            foreach (var u in universes.Values) Array.Clear(u, 0, 512);
            var touched = new HashSet<int>();
            if (p.MatrixEnabled && !p.MatrixDdp)
            {
                int chPerUni = p.PixelsPerUniverse * 3;
                for (int off = 0, k = 0; off < n * 3; off += chPerUni, k++)
                {
                    int uni = p.StartUniverse + k;
                    byte[] ub;
                    if (!universes.TryGetValue(uni, out ub)) { ub = new byte[512]; universes[uni] = ub; }
                    Buffer.BlockCopy(outData, off, ub, 0, Math.Min(chPerUni, n * 3 - off));
                    touched.Add(uni);
                }
            }
            float fmul = Blackout ? 0f : Master / 100f;
            Rig.Compute(dt, preview, w, h, fmul, universes);
            lock (Rig.Lock) foreach (var f in Rig.Fixtures) if (f.T != null) touched.Add(f.Universe);

            if (OutputEnabled)
            {
                output.BeginFrame();
                if (p.MatrixEnabled && p.MatrixDdp) output.SendDdp(p.DdpIP, outData, n * 3);
                var list = new List<int>(touched);
                list.Sort();
                foreach (int uni in list) output.SendDmx(p, uni, universes[uni]);
                UniversesSent = list.Count;
            }
            else UniversesSent = 0;
            }
        }

        // copy of one DMX universe as last sent (for the DMX monitor)
        public byte[] GetUniverse(int uni)
        {
            var r = new byte[512];
            byte[] u;
            lock (dmxLock) { if (universes.TryGetValue(uni, out u)) Buffer.BlockCopy(u, 0, r, 0, 512); }
            return r;
        }

        // where R,G,B land within each 3-byte pixel for the given wire order
        static void Order(ColorOrder o, out int r, out int g, out int b)
        {
            string s = o.ToString();
            r = s.IndexOf('R'); g = s.IndexOf('G'); b = s.IndexOf('B');
        }

        void RenderScene(List<LayerSettings> layers, float[] dst, int w, int h, double dt, bool reportStatus)
        {
            Array.Clear(dst, 0, dst.Length);
            for (int i = 0; i < layers.Count && i < LayerCount; i++)
            {
                LayerSettings s = layers[i];
                string key = s.SourceKey(i, w, h);
                if (reportStatus) LayerStatus[i] = "";
                if (key == null) continue;
                used.Add(key);
                ISource src;
                if (!sources.TryGetValue(key, out src))
                {
                    src = Create(s, w, h);
                    sources[key] = src;
                }
                s.Phase += dt * s.Speed;
                if (reportStatus) LayerStatus[i] = src.Status;
                if (!s.Enabled || s.Opacity <= 0) continue;
                src.Render(tmp, w, h, s, dt);
                if (s.FlipH || s.FlipV) Flip(tmp, w, h, s.FlipH, s.FlipV);
                Blend(dst, tmp, s.Blend, s.Opacity / 100f);
            }
        }

        ISource Create(LayerSettings s, int w, int h)
        {
            switch (s.Source)
            {
                case SourceType.Effect: return new EffectSource();
                case SourceType.Screen: return new ScreenSource();
                case SourceType.Image: return new ImageSource(s.FilePath, w, h, s.Fit);
                case SourceType.Text: return new TextSource();
                case SourceType.Video:
                case SourceType.Camera:
                    {
                        string ff = FfmpegSource.Find(FfmpegPath);
                        if (ff == null) return new ErrorSource("FFmpeg not found — install it (see Setup tab)");
                        return s.Source == SourceType.Video
                            ? FfmpegSource.OpenFile(ff, s.FilePath, w, h, s.Fit)
                            : FfmpegSource.OpenCamera(ff, s.Device, w, h, s.Fit);
                    }
            }
            return new ErrorSource("");
        }

        class ErrorSource : ISource
        {
            readonly string msg;
            public ErrorSource(string m) { msg = m; }
            public string Status { get { return msg; } }
            public void Render(float[] buf, int w, int h, LayerSettings s, double dt) { Array.Clear(buf, 0, buf.Length); }
            public void Dispose() { }
        }

        static void Flip(float[] b, int w, int h, bool fh, bool fv)
        {
            if (fh)
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w / 2; x++)
                    {
                        int a = (y * w + x) * 3, c = (y * w + (w - 1 - x)) * 3;
                        for (int k = 0; k < 3; k++) { float t = b[a + k]; b[a + k] = b[c + k]; b[c + k] = t; }
                    }
            if (fv)
                for (int y = 0; y < h / 2; y++)
                    for (int x = 0; x < w * 3; x++)
                    {
                        int a = y * w * 3 + x, c = (h - 1 - y) * w * 3 + x;
                        float t = b[a]; b[a] = b[c]; b[c] = t;
                    }
        }

        static void Blend(float[] d, float[] s, BlendMode mode, float a)
        {
            for (int i = 0; i < d.Length; i++)
            {
                float b = d[i], v = s[i], r;
                switch (mode)
                {
                    case BlendMode.Add: r = b + v * a; break;
                    case BlendMode.Screen: r = 1 - (1 - b) * (1 - v * a); break;
                    case BlendMode.Multiply: r = b + (b * v - b) * a; break;
                    case BlendMode.Lighten: r = b + (Math.Max(b, v) - b) * a; break;
                    case BlendMode.Subtract: r = b - v * a; break;
                    default: r = b + (v - b) * a; break;
                }
                d[i] = r < 0 ? 0 : (r > 1 ? 1 : r);
            }
        }

        // ---- wiring map
        public static int[] BuildMap(PatchSettings p)
        {
            int W = p.Width, H = p.Height;
            int pw = W / p.PanelsX, ph = H / p.PanelsY;
            var map = new int[W * H];
            int n = 0;
            for (int py = 0; py < p.PanelsY; py++)
                for (int px = 0; px < p.PanelsX; px++)
                    for (int k = 0; k < pw * ph; k++)
                    {
                        int lx, ly;
                        LocalXY(k, pw, ph, p, out lx, out ly);
                        map[n++] = (py * ph + ly) * W + px * pw + lx;
                    }
            return map;
        }

        static void LocalXY(int k, int pw, int ph, PatchSettings p, out int x, out int y)
        {
            bool top = p.StartCorner == Corner.TopLeft || p.StartCorner == Corner.TopRight;
            bool left = p.StartCorner == Corner.TopLeft || p.StartCorner == Corner.BottomLeft;
            if (p.Wiring == Wiring.Horizontal)
            {
                int r = k / pw, c = k % pw;
                bool l2r = left;
                if (p.Serpentine && (r & 1) == 1) l2r = !l2r;
                x = l2r ? c : pw - 1 - c;
                y = top ? r : ph - 1 - r;
            }
            else
            {
                int col = k / ph, c = k % ph;
                bool t2b = top;
                if (p.Serpentine && (col & 1) == 1) t2b = !t2b;
                y = t2b ? c : ph - 1 - c;
                x = left ? col : pw - 1 - col;
            }
        }

        // ---- test patterns (drawn in wire order so they show the real cabling)
        void ApplyTest(PatchSettings p, float[] c, int n)
        {
            int ppu = p.PixelsPerUniverse;
            int panelPx = (p.Width / p.PanelsX) * (p.Height / p.PanelsY);
            int head = (int)(testClock * Math.Max(20, n / 8.0)) % n;
            int phase = (int)testClock % 3;
            for (int k = 0; k < n; k++)
            {
                float r = 0, g = 0, b = 0;
                switch (Test)
                {
                    case TestPattern.WiringWalk:
                        {
                            int d = head - k; if (d < 0) d += n;
                            if (d < 10) { r = g = b = 1 - d / 10f; }
                            if (k == 0) { r = 1; g = 0; b = 0; }                 // first pixel = red
                            else if (k % ppu == 0) { r = 0; g = 0.6f; b = 0; }   // universe starts = green
                            break;
                        }
                    case TestPattern.UniverseColors:
                        Px.Hsv((k / ppu) * 0.618f, 1, (k % ppu == 0) ? 1f : 0.6f, out r, out g, out b); break;
                    case TestPattern.PanelColors:
                        Px.Hsv((k / panelPx) * 0.618f, 1, 0.7f, out r, out g, out b); break;
                    case TestPattern.RGBCycle:
                        if (phase == 0) r = 1; else if (phase == 1) g = 1; else b = 1; break;
                    default:
                        r = g = b = 1; break;
                }
                int i = map[k] * 3;
                c[i] = r; c[i + 1] = g; c[i + 2] = b;
            }
        }

        public void Dispose()
        {
            running = false;
            if (thread != null) thread.Join(1000);
            foreach (var s in sources.Values) { try { s.Dispose(); } catch { } }
            sources.Clear();
            output.Dispose();
            if (Os.IsWindows) timeEndPeriod(1);
        }
    }
}
