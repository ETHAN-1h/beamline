using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace Beamline
{
    static class Theme
    {
        // console palette: black background, grey tiles, dark red for "selected"
        public static readonly Color Bg = Color.FromArgb(0, 0, 0);
        public static readonly Color Panel = Color.FromArgb(8, 8, 9);
        public static readonly Color Button = Color.FromArgb(40, 40, 42);
        public static readonly Color Input = Color.FromArgb(22, 22, 24);
        public static readonly Color Border = Color.FromArgb(62, 62, 66);
        public static readonly Color Text = Color.FromArgb(235, 235, 235);
        public static readonly Color Dim = Color.FromArgb(150, 150, 150);
        public static readonly Color Accent = Color.FromArgb(128, 26, 26);
        public static readonly Color Tile = Color.FromArgb(38, 38, 40);
        public static readonly Color TileEmpty = Color.FromArgb(0, 0, 0);
        public static readonly Color Go = Color.FromArgb(30, 140, 70);
        public static readonly Color Danger = Color.FromArgb(200, 40, 40);
        public static float Scale = 1f;
        public static int S(int v) { return (int)Math.Round(v * Scale); }
    }

    // ---------------------------------------------------------------- LED preview
    class LedView : Control
    {
        Bitmap frame, mask;
        int fw, fh, maskCell = -1, maskW, maskH;

        public LedView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(10, 10, 12);
        }

        public void SetFrame(byte[] rgb, int w, int h)
        {
            if (w <= 0 || h <= 0 || rgb.Length < w * h * 3) return;
            if (frame == null || fw != w || fh != h)
            {
                if (frame != null) frame.Dispose();
                frame = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                fw = w; fh = h;
            }
            var bd = frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            var px = new byte[bd.Stride * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int s = (y * w + x) * 3, d = y * bd.Stride + x * 4;
                    px[d] = rgb[s + 2]; px[d + 1] = rgb[s + 1]; px[d + 2] = rgb[s]; px[d + 3] = 255;
                }
            Marshal.Copy(px, 0, bd.Scan0, px.Length);
            frame.UnlockBits(bd);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (frame == null) return;
            int m = Theme.S(16);
            float cell = Math.Min((Width - 2f * m) / fw, (Height - 2f * m) / fh);
            if (cell <= 0) return;
            if (cell >= 3) cell = (float)Math.Floor(cell);
            int dw = (int)(cell * fw), dh = (int)(cell * fh);
            int x0 = (Width - dw) / 2, y0 = (Height - dh) / 2;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(frame, new Rectangle(x0, y0, dw, dh));
            if (cell >= 5)
            {
                int c = (int)cell;
                if (mask == null || maskCell != c || maskW != fw || maskH != fh) BuildMask(c);
                g.DrawImageUnscaled(mask, x0, y0);
            }
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, x0 - 1, y0 - 1, dw + 1, dh + 1);
        }

        void BuildMask(int c)
        {
            if (mask != null) mask.Dispose();
            mask = new Bitmap(fw * c, fh * c, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(mask))
            using (var clear = new SolidBrush(Color.Transparent))
            {
                g.Clear(BackColor);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float inset = Math.Max(1f, c * 0.12f);
                for (int y = 0; y < fh; y++)
                    for (int x = 0; x < fw; x++)
                        g.FillEllipse(clear, x * c + inset, y * c + inset, c - 2 * inset, c - 2 * inset);
            }
            maskCell = c; maskW = fw; maskH = fh;
        }
    }

    // ---------------------------------------------------------------- Drag a rectangle on screen
    class RegionPicker : Form
    {
        Point start; bool drag;
        public Rectangle Result;

        public RegionPicker()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            TopMost = true; ShowInTaskbar = false;
            BackColor = Color.Black; Opacity = 0.45;
            Cursor = Cursors.Cross; DoubleBuffered = true; KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
            MouseDown += (s, e) => { start = PointToScreen(e.Location); drag = true; };
            MouseMove += (s, e) =>
            {
                if (!drag) return;
                Point p = PointToScreen(e.Location);
                Result = Rectangle.FromLTRB(Math.Min(start.X, p.X), Math.Min(start.Y, p.Y), Math.Max(start.X, p.X), Math.Max(start.Y, p.Y));
                Invalidate();
            };
            MouseUp += (s, e) =>
            {
                drag = false;
                DialogResult = Result.Width > 4 && Result.Height > 4 ? DialogResult.OK : DialogResult.Cancel;
                Close();
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var f = new Font("Segoe UI", 16f))
                g.DrawString("Drag to select the capture area  ·  Esc to cancel", f, Brushes.White, 40, 40);
            if (Result.Width > 0)
            {
                var r = new Rectangle(Result.X - Bounds.X, Result.Y - Bounds.Y, Result.Width, Result.Height);
                g.FillRectangle(Brushes.White, r);
                using (var p = new Pen(Color.Red, 3)) g.DrawRectangle(p, r);
                using (var f = new Font("Segoe UI", 12f))
                    g.DrawString(Result.Width + " × " + Result.Height, f, Brushes.Black, r.X + 6, r.Y + 6);
            }
        }
    }

    // ---------------------------------------------------------------- Main window
    public partial class MainForm : Form
    {
        Engine engine;
        List<LayerSettings> live;
        List<Cue> cues = new List<Cue>();
        int sel = 0, currentCue = -1;
        bool loading;
        string showPath;
        string ffmpegPath = "";
        readonly string autoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Beamline.show.xml");
        readonly string oldAutoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LumaGrid.show.xml");   // before the rename

        LedView view;
        Label lblStatus, lblMaster;
        TrackBar tbMaster;
        Button btnBlackout;
        CheckBox chkOutput;
        Control[] pages; Button[] tabs;
        Timer timer;
        int tick;

        // layers page
        readonly CheckBox[] chkEn = new CheckBox[Engine.LayerCount];
        readonly Button[] btnLayer = new Button[Engine.LayerCount];
        readonly TrackBar[] tbOpa = new TrackBar[Engine.LayerCount];
        readonly Label[] lblOpa = new Label[Engine.LayerCount];
        Label lblLayerTitle, lblLayerStatus, lblSpeed, lblSize, lblAngle;
        ComboBox cbSource, cbEffect, cbBlend, cbFit, cbCam;
        TextBox tbFile, tbText;
        NumericUpDown nX, nY, nW, nH;
        Button btnC1, btnC2;
        TrackBar tbSpeed, tbSize, tbAngle;
        CheckBox chkFH, chkFV;
        readonly Dictionary<string, List<Control>> rows = new Dictionary<string, List<Control>>();

        // cues page
        ListBox lbCues;
        NumericUpDown nFadeNew, nCueFade;
        TextBox tbCueName;

        // setup page
        NumericUpDown nWidth, nHeight, nPX, nPY, nUni, nPPU, nFps, nGamma;
        ComboBox cbWiring, cbCorner, cbOrder, cbProto, cbTest;
        CheckBox chkSerp, chkMatrixOn, chkDdp;
        TextBox tbDdpIP;
        TextBox tbIP, tbUniIPs, tbFfmpeg;
        Label lblPatchInfo, lblFfmpeg;

        static int S(int v) { return Theme.S(v); }

        public MainForm()
        {
            Text = "Beamline " + AppInfo.Display;
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            Size = new Size(S(1360), S(860));
            MinimumSize = new Size(S(1000), S(640));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            ShowFile show = null;
            try { if (File.Exists(autoPath)) show = LoadShowFile(autoPath); else if (File.Exists(oldAutoPath)) show = LoadShowFile(oldAutoPath); } catch { }
            if (show == null) show = DemoShow();
            NormalizeLayers(show);
            Library.LoadUser();
            rig = new Rig();
            ApplyRigFromShow(show);

            engine = new Engine(show.Patch, show.Layers, rig);
            live = show.Layers;
            cues = show.Cues ?? new List<Cue>();
            ffmpegPath = show.FfmpegPath ?? "";
            engine.FfmpegPath = ffmpegPath;

            BuildUi();
            loading = true;
            tbMaster.Value = Math.Max(0, Math.Min(100, show.Master));
            engine.Master = tbMaster.Value;
            loading = false;
            LoadPatchUi(engine.Patch);
            tbFfmpeg.Text = ffmpegPath;
            UpdateFfmpegLabel();
            SelectLayer(0);
            RefreshCues();
            RebuildGroups();
            RefreshPatchList();
            SetSelection(new List<int>());
            ShowPage(0);

            engine.Start();
            timer = new Timer();
            timer.Interval = 33;
            timer.Tick += OnTick;
            timer.Start();
        }

        // ============================================================ layout
        void BuildUi()
        {
            view = new LedView();
            view.Dock = DockStyle.Fill;
            view.AllowDrop = true;
            view.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            view.DragDrop += OnDropFile;

            // ---- right side: tab buttons + pages
            var right = new Panel();
            right.Dock = DockStyle.Right; right.Width = S(540); right.BackColor = Theme.Panel;
            right.Padding = new Padding(S(8), 0, S(4), S(4));

            var tabBar = new FlowLayoutPanel();
            tabBar.Dock = DockStyle.Top; tabBar.Height = S(44); tabBar.Padding = new Padding(0, S(6), 0, 0);
            string[] names = { "Program", "Layers", "Cues", "Patch", "Setup" };
            tabs = new Button[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                tabs[i] = Btn(names[i], (s, e) => ShowPage(idx));
                tabs[i].AutoSize = false; tabs[i].Size = new Size(S(96), S(32));
                tabBar.Controls.Add(tabs[i]);
            }
            fixView = new FixtureView();
            fixView.Rig = rig; fixView.Dock = DockStyle.Fill;
            fixView.SelectionChanged = ids => SetSelection(ids);
            pages = new Control[] { BuildProgramPage(), BuildLayersPage(), BuildCuesPage(), BuildPatchPage(), BuildSetupPage() };
            var host = new Panel(); host.Dock = DockStyle.Fill;
            foreach (var p in pages) { p.Dock = DockStyle.Fill; host.Controls.Add(p); }
            right.Controls.Add(host);
            right.Controls.Add(tabBar);

            // ---- top bar
            var top = new FlowLayoutPanel();
            top.Dock = DockStyle.Top; top.Height = S(52); top.BackColor = Theme.Panel;
            top.Padding = new Padding(S(8), S(8), S(8), 0); top.WrapContents = false;
            top.Controls.Add(Btn("Open…", (s, e) => OpenShow()));
            top.Controls.Add(Btn("Save", (s, e) => SaveShow(false)));
            top.Controls.Add(Btn("Save as…", (s, e) => SaveShow(true)));
            top.Controls.Add(Spacer(S(16)));
            btnBlackout = Btn("BLACKOUT", (s, e) => SetBlackout(!engine.Blackout));
            btnBlackout.Font = new Font(Font, FontStyle.Bold);
            top.Controls.Add(btnBlackout);
            top.Controls.Add(Spacer(S(8)));
            top.Controls.Add(Lbl("Master"));
            tbMaster = Track(0, 100); tbMaster.Width = S(180); tbMaster.BackColor = Theme.Panel;
            tbMaster.ValueChanged += (s, e) => { engine.Master = tbMaster.Value; lblMaster.Text = tbMaster.Value + "%"; };
            top.Controls.Add(tbMaster);
            lblMaster = Lbl("100%"); lblMaster.Width = S(44); lblMaster.AutoSize = false;
            top.Controls.Add(lblMaster);
            chkOutput = Chk("Output live");
            chkOutput.Checked = true;
            chkOutput.CheckedChanged += (s, e) => engine.OutputEnabled = chkOutput.Checked;
            top.Controls.Add(chkOutput);
            top.Controls.Add(Spacer(S(8)));
            lblStatus = Lbl(""); lblStatus.ForeColor = Theme.Dim;
            top.Controls.Add(lblStatus);

            var split = new SplitContainer();
            split.Dock = DockStyle.Fill; split.Orientation = Orientation.Horizontal;
            split.BackColor = Theme.Border; split.SplitterWidth = S(5);
            split.Panel1.BackColor = Theme.Bg; split.Panel2.BackColor = Theme.Bg;
            split.Panel1.Controls.Add(fixView);
            split.Panel1.Controls.Add(PaneTitle("FIXTURES"));
            split.Panel2.Controls.Add(view);
            split.Panel2.Controls.Add(PaneTitle("LED MATRIX   (drop video / image files here)"));
            Shown += (s, e) => { try { split.SplitterDistance = split.Height * 55 / 100; } catch { } };
            Controls.Add(split);
            Controls.Add(right);
            Controls.Add(top);
        }

        Control BuildLayersPage()
        {
            var page = Page();
            page.Controls.Add(Header("Layers  (top of list = bottom of the stack)"));
            for (int i = 0; i < Engine.LayerCount; i++)
            {
                int idx = i;
                var row = Flow();
                chkEn[i] = Chk("");
                chkEn[i].Margin = new Padding(0, S(8), 0, 0);
                chkEn[i].CheckedChanged += (s, e) => { if (!loading) live[idx].Enabled = chkEn[idx].Checked; };
                btnLayer[i] = Btn("", (s, e) => SelectLayer(idx));
                btnLayer[i].AutoSize = false; btnLayer[i].Size = new Size(S(250), S(30));
                btnLayer[i].TextAlign = ContentAlignment.MiddleLeft;
                tbOpa[i] = Track(0, 100); tbOpa[i].Width = S(100);
                tbOpa[i].ValueChanged += (s, e) =>
                {
                    lblOpa[idx].Text = tbOpa[idx].Value + "%";
                    if (!loading) live[idx].Opacity = tbOpa[idx].Value;
                };
                lblOpa[i] = Lbl("100%"); lblOpa[i].AutoSize = false; lblOpa[i].Width = S(40);
                row.Controls.Add(chkEn[i]); row.Controls.Add(btnLayer[i]); row.Controls.Add(tbOpa[i]); row.Controls.Add(lblOpa[i]);
                page.Controls.Add(row);
            }

            lblLayerTitle = Header("Layer 1");
            lblLayerTitle.Margin = new Padding(0, S(14), 0, S(4));
            page.Controls.Add(lblLayerTitle);

            var g = Grid();
            EventHandler ch = PropsChanged;

            cbSource = Combo(Enum.GetNames(typeof(SourceType)));
            cbSource.SelectedIndexChanged += OnSourceChanged;
            AddRow(g, null, "Source", cbSource);

            cbEffect = Combo(EffectSource.Names);
            cbEffect.SelectedIndexChanged += ch;
            AddRow(g, "effect", "Effect", cbEffect);

            tbFile = Txt(S(250)); tbFile.ReadOnly = true;
            AddRow(g, "file", "File", Flow(tbFile, Btn("Browse…", (s, e) => BrowseFile())));

            cbCam = Combo(new string[0]); cbCam.Width = S(250);
            cbCam.SelectedIndexChanged += ch;
            AddRow(g, "camera", "Camera", Flow(cbCam, Btn("Find", (s, e) => FindCameras())));

            nX = Num(-20000, 20000, S(62)); nY = Num(-20000, 20000, S(62));
            nW = Num(1, 20000, S(62)); nH = Num(1, 20000, S(62));
            foreach (var n in new[] { nX, nY, nW, nH }) n.ValueChanged += ch;
            AddRow(g, "screen", "Region", Flow(Lbl("X"), nX, Lbl("Y"), nY, Lbl("W"), nW, Lbl("H"), nH));
            AddRow(g, "screen", "", Flow(Btn("Pick region…", (s, e) => PickRegion()), Btn("Whole screen", (s, e) => WholeScreen())));

            tbText = Txt(S(300));
            tbText.TextChanged += ch;
            AddRow(g, "text", "Text", tbText);

            btnC1 = Btn("", (s, e) => PickColor(btnC1)); btnC1.AutoSize = false; btnC1.Size = new Size(S(90), S(28));
            btnC2 = Btn("", (s, e) => PickColor(btnC2)); btnC2.AutoSize = false; btnC2.Size = new Size(S(90), S(28));
            AddRow(g, "colors", "Colors", Flow(btnC1, btnC2, Btn("Swap", (s, e) => SwapColors())));

            tbSpeed = Track(0, 400); tbSpeed.ValueChanged += ch; lblSpeed = Lbl("");
            AddRow(g, "speed", "Speed", Flow(tbSpeed, lblSpeed));
            tbSize = Track(1, 100); tbSize.ValueChanged += ch; lblSize = Lbl("");
            AddRow(g, "size", "Size", Flow(tbSize, lblSize));
            tbAngle = Track(0, 359); tbAngle.ValueChanged += ch; lblAngle = Lbl("");
            AddRow(g, "angle", "Angle", Flow(tbAngle, lblAngle));

            cbFit = Combo(Enum.GetNames(typeof(FitMode)));
            cbFit.SelectedIndexChanged += ch;
            AddRow(g, "fit", "Fit", cbFit);

            cbBlend = Combo(Enum.GetNames(typeof(BlendMode)));
            cbBlend.SelectedIndexChanged += ch;
            AddRow(g, null, "Blend", cbBlend);

            chkFH = Chk("Flip horizontal"); chkFV = Chk("Flip vertical");
            chkFH.CheckedChanged += ch; chkFV.CheckedChanged += ch;
            AddRow(g, null, "", Flow(chkFH, chkFV));

            lblLayerStatus = Lbl(""); lblLayerStatus.ForeColor = Color.FromArgb(255, 170, 60);
            lblLayerStatus.MaximumSize = new Size(S(330), 0);
            AddRow(g, null, "", lblLayerStatus);

            page.Controls.Add(g);
            page.Controls.Add(Hint("Tip: drag a video or image file onto the preview to load it into the selected layer. " +
                                   "Use blend Add or Screen on upper layers so black areas let lower layers show through."));
            return page;
        }

        Control BuildCuesPage()
        {
            var page = Page();
            page.Controls.Add(Header("Playback"));
            var goBtn = Btn("GO  ▶", (s, e) => GoNext());
            goBtn.AutoSize = false; goBtn.Size = new Size(S(300), S(64));
            goBtn.BackColor = Theme.Go; goBtn.Font = new Font(Font.FontFamily, 18f, FontStyle.Bold);
            var back = Btn("◀ Back", (s, e) => GoTo(currentCue - 1));
            back.AutoSize = false; back.Size = new Size(S(120), S(64));
            page.Controls.Add(Flow(goBtn, back));
            page.Controls.Add(Hint("Space = GO, Ctrl+B = blackout. Double-click a cue to jump to it."));

            lbCues = new ListBox();
            lbCues.Size = new Size(S(440), S(300));
            lbCues.BackColor = Theme.Input; lbCues.ForeColor = Theme.Text; lbCues.BorderStyle = BorderStyle.FixedSingle;
            lbCues.DrawMode = DrawMode.OwnerDrawFixed; lbCues.ItemHeight = S(26);
            lbCues.DrawItem += DrawCue;
            lbCues.DoubleClick += (s, e) => { if (lbCues.SelectedIndex >= 0) GoTo(lbCues.SelectedIndex); };
            lbCues.SelectedIndexChanged += (s, e) => LoadCueEditor();
            page.Controls.Add(lbCues);

            nFadeNew = NumD(0, 60, S(70), 2.0m);
            page.Controls.Add(Flow(
                Btn("● Record new", (s, e) => RecordCue()),
                Btn("Update", (s, e) => UpdateCue()),
                Btn("Delete", (s, e) => DeleteCue()),
                Btn("Release", (s, e) => ReleaseCues()),
                Btn("▲", (s, e) => MoveCue(-1)),
                Btn("▼", (s, e) => MoveCue(1))));
            page.Controls.Add(Flow(Lbl("Fade for new cues (s)"), nFadeNew));

            page.Controls.Add(Header("Selected cue"));
            var g = Grid();
            tbCueName = Txt(S(260));
            tbCueName.TextChanged += (s, e) =>
            {
                int i = lbCues.SelectedIndex;
                if (loading || i < 0) return;
                cues[i].Name = tbCueName.Text; lbCues.Invalidate();
            };
            AddRow(g, null, "Name", tbCueName);
            nCueFade = NumD(0, 60, S(70), 2.0m);
            nCueFade.ValueChanged += (s, e) =>
            {
                int i = lbCues.SelectedIndex;
                if (loading || i < 0) return;
                cues[i].Fade = (double)nCueFade.Value; lbCues.Invalidate();
            };
            AddRow(g, null, "Fade (s)", nCueFade);
            page.Controls.Add(g);
            page.Controls.Add(Hint("Record new stores everything on all 4 layers as a cue. Update overwrites the selected cue " +
                                   "with what's live now. GO crossfades to the next cue using its fade time."));
            return page;
        }

        Control BuildSetupPage()
        {
            var page = Page();
            EventHandler info = (s, e) => UpdatePatchInfo();
            page.Controls.Add(Header("DMX output (fixtures + matrix)"));
            var g2 = Grid();
            cbProto = Combo(new[] { "Art-Net", "sACN (E1.31)" });
            cbProto.SelectedIndexChanged += info;
            AddRow(g2, null, "Protocol", cbProto);
            tbIP = Txt(S(200)); tbIP.TextChanged += info;
            AddRow(g2, null, "Target IP", tbIP);
            AddRow(g2, null, "", Hint("255.255.255.255 = broadcast to the whole network. For sACN leave blank to use multicast.", S(330)));
            tbUniIPs = Txt(S(300));
            AddRow(g2, null, "Per-universe IPs", tbUniIPs);
            AddRow(g2, null, "", Hint("Optional, e.g.  3=192.168.1.51; 4=192.168.1.51  (when universes go to different nodes)", S(330)));
            nFps = Num(5, 120, S(70));
            AddRow(g2, null, "Frame rate", Flow(nFps, Lbl("fps")));
            page.Controls.Add(g2);

            page.Controls.Add(Header("LED matrix"));
            var g = Grid();
            chkMatrixOn = Chk("Send the LED matrix"); chkMatrixOn.CheckedChanged += info;
            AddRow(g, null, "", chkMatrixOn);
            nWidth = Num(1, 512, S(80)); nHeight = Num(1, 512, S(80));
            nWidth.ValueChanged += info; nHeight.ValueChanged += info;
            AddRow(g, null, "Size (W × H)", Flow(nWidth, Lbl("×"), nHeight, Lbl("pixels")));
            nPX = Num(1, 64, S(60)); nPY = Num(1, 64, S(60));
            nPX.ValueChanged += info; nPY.ValueChanged += info;
            AddRow(g, null, "Panels (X × Y)", Flow(nPX, Lbl("×"), nPY, Lbl("chained left→right, top→bottom")));
            cbWiring = Combo(new[] { "Horizontal (rows)", "Vertical (columns)" });
            AddRow(g, null, "Strip runs", cbWiring);
            cbCorner = Combo(new[] { "Top left", "Top right", "Bottom left", "Bottom right" });
            AddRow(g, null, "First pixel", cbCorner);
            chkSerp = Chk("Serpentine / zig-zag");
            AddRow(g, null, "", chkSerp);
            cbOrder = Combo(Enum.GetNames(typeof(ColorOrder)));
            AddRow(g, null, "Color order", cbOrder);
            nUni = Num(0, 63999, S(80)); nUni.ValueChanged += info;
            AddRow(g, null, "Start universe", nUni);
            nPPU = Num(1, 170, S(80)); nPPU.ValueChanged += info;
            AddRow(g, null, "Pixels / universe", nPPU);
            nGamma = NumD(1, 3.5m, S(70), 2.2m); nGamma.Increment = 0.1m;
            AddRow(g, null, "Gamma", nGamma);
            chkDdp = Chk("Send matrix by DDP instead (WLED)"); chkDdp.CheckedChanged += info;
            tbDdpIP = Txt(S(140)); tbDdpIP.TextChanged += info;
            AddRow(g, null, "", Flow(chkDdp, Lbl("IP"), tbDdpIP));
            page.Controls.Add(g);

            var apply = Btn("Apply setup", (s, e) => ApplyPatch());
            apply.BackColor = Theme.Accent; apply.Font = new Font(Font, FontStyle.Bold);
            page.Controls.Add(apply);
            lblPatchInfo = Lbl(""); lblPatchInfo.ForeColor = Theme.Dim; lblPatchInfo.Margin = new Padding(0, S(6), 0, S(6));
            page.Controls.Add(lblPatchInfo);

            page.Controls.Add(Header("Test"));
            cbTest = Combo(new[] { "Off", "Wiring walk (red = pixel 1, green = universe start)", "Universe colors", "Panel colors", "R → G → B cycle", "All white" });
            cbTest.Width = S(360);
            cbTest.SelectedIndexChanged += (s, e) => engine.Test = (TestPattern)cbTest.SelectedIndex;
            page.Controls.Add(cbTest);

            page.Controls.Add(Header("Video (FFmpeg)"));
            tbFfmpeg = Txt(S(300));
            tbFfmpeg.TextChanged += (s, e) => { ffmpegPath = tbFfmpeg.Text.Trim(); engine.FfmpegPath = ffmpegPath; UpdateFfmpegLabel(); };
            page.Controls.Add(Flow(tbFfmpeg, Btn("Browse…", (s, e) =>
            {
                using (var d = new OpenFileDialog())
                {
                    d.Filter = "ffmpeg.exe|ffmpeg.exe|Programs|*.exe";
                    if (d.ShowDialog(this) == DialogResult.OK) tbFfmpeg.Text = d.FileName;
                }
            })));
            lblFfmpeg = Lbl(""); lblFfmpeg.MaximumSize = new Size(S(420), 0);
            page.Controls.Add(lblFfmpeg);
            return page;
        }

        // ============================================================ widgets
        static FlowLayoutPanel Page()
        {
            var p = new FlowLayoutPanel();
            p.FlowDirection = FlowDirection.TopDown; p.WrapContents = false; p.AutoScroll = true;
            p.Padding = new Padding(0, 0, S(10), S(10));
            return p;
        }

        static Button Btn(string text, EventHandler click)
        {
            var b = new Button();
            b.Text = text; b.AutoSize = true; b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Theme.Border;
            b.BackColor = Theme.Button; b.ForeColor = Theme.Text; b.UseVisualStyleBackColor = false;
            b.Padding = new Padding(S(6), S(2), S(6), S(2));
            b.Cursor = Cursors.Hand;
            if (click != null) b.Click += click;
            return b;
        }

        static Label Lbl(string t)
        {
            var l = new Label(); l.Text = t; l.AutoSize = true; l.ForeColor = Theme.Text;
            l.Margin = new Padding(S(3), S(8), S(3), 0);
            return l;
        }

        static Label Header(string t)
        {
            var l = Lbl(t); l.Font = new Font("Segoe UI Semibold", 11f); l.ForeColor = Theme.Text;
            l.Margin = new Padding(0, S(12), 0, S(4));
            return l;
        }

        static Label Hint(string t) { return Hint(t, S(440)); }
        static Label Hint(string t, int width)
        {
            var l = Lbl(t); l.ForeColor = Theme.Dim; l.MaximumSize = new Size(width, 0);
            l.Margin = new Padding(0, S(4), 0, S(4));
            return l;
        }

        static CheckBox Chk(string t)
        {
            var c = new CheckBox(); c.Text = t; c.AutoSize = true; c.ForeColor = Theme.Text;
            c.Margin = new Padding(S(3), S(6), S(8), 0);
            return c;
        }

        static ComboBox Combo(IEnumerable<string> items)
        {
            var c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList; c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Theme.Input; c.ForeColor = Theme.Text; c.Width = S(220);
            foreach (var i in items) c.Items.Add(i);
            return c;
        }

        static TextBox Txt(int w)
        {
            var t = new TextBox(); t.Width = w; t.BackColor = Theme.Input; t.ForeColor = Theme.Text;
            t.BorderStyle = BorderStyle.FixedSingle; t.Margin = new Padding(S(3), S(4), S(3), S(3));
            return t;
        }

        static NumericUpDown Num(int min, int max, int w)
        {
            var n = new NumericUpDown(); n.Minimum = min; n.Maximum = max; n.Width = w;
            n.BackColor = Theme.Input; n.ForeColor = Theme.Text; n.BorderStyle = BorderStyle.FixedSingle;
            n.Margin = new Padding(S(3), S(4), S(3), S(3));
            return n;
        }

        static NumericUpDown NumD(decimal min, decimal max, int w, decimal val)
        {
            var n = new NumericUpDown(); n.Minimum = min; n.Maximum = max; n.Width = w;
            n.DecimalPlaces = 1; n.Increment = 0.5m; n.Value = val;
            n.BackColor = Theme.Input; n.ForeColor = Theme.Text; n.BorderStyle = BorderStyle.FixedSingle;
            n.Margin = new Padding(S(3), S(4), S(3), S(3));
            return n;
        }

        static TrackBar Track(int min, int max)
        {
            var t = new TrackBar(); t.Minimum = min; t.Maximum = max; t.TickStyle = TickStyle.None;
            t.AutoSize = false; t.Height = S(28); t.Width = S(220); t.BackColor = Theme.Panel;
            t.LargeChange = Math.Max(1, (max - min) / 10);
            return t;
        }

        static FlowLayoutPanel Flow(params Control[] cs)
        {
            var f = new FlowLayoutPanel(); f.AutoSize = true; f.WrapContents = false; f.Margin = new Padding(0);
            foreach (var c in cs) f.Controls.Add(c);
            return f;
        }

        static Control Spacer(int w) { var p = new Panel(); p.Width = w; p.Height = 1; return p; }

        static TableLayoutPanel Grid()
        {
            var t = new TableLayoutPanel(); t.ColumnCount = 2; t.AutoSize = true;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(110)));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.Margin = new Padding(0);
            return t;
        }

        void AddRow(TableLayoutPanel t, string key, string label, Control c)
        {
            var l = Lbl(label); l.ForeColor = Theme.Dim;
            int r = t.Controls.Count / 2;
            t.Controls.Add(l, 0, r);
            t.Controls.Add(c, 1, r);
            if (key != null)
            {
                List<Control> list;
                if (!rows.TryGetValue(key, out list)) { list = new List<Control>(); rows[key] = list; }
                list.Add(l); list.Add(c);
            }
        }

        void ShowPage(int i)
        {
            for (int k = 0; k < pages.Length; k++)
            {
                pages[k].Visible = k == i;
                tabs[k].BackColor = k == i ? Theme.Accent : Theme.Button;
            }
        }

        // ============================================================ layers
        void SelectLayer(int i)
        {
            sel = i;
            LoadLayer();
        }

        void LoadLayer()
        {
            loading = true;
            var s = live[sel];
            lblLayerTitle.Text = "Layer " + (sel + 1);
            cbSource.SelectedIndex = (int)s.Source;
            int fx = Array.IndexOf(EffectSource.Names, s.Effect);
            cbEffect.SelectedIndex = fx < 0 ? 0 : fx;
            tbFile.Text = s.FilePath;
            cbCam.Items.Clear();
            if (!string.IsNullOrEmpty(s.Device)) { cbCam.Items.Add(s.Device); cbCam.SelectedIndex = 0; }
            nX.Value = Clamp(s.RegionX, nX); nY.Value = Clamp(s.RegionY, nY);
            nW.Value = Clamp(s.RegionW, nW); nH.Value = Clamp(s.RegionH, nH);
            tbText.Text = s.Text;
            SetSwatch(btnC1, s.Color1); SetSwatch(btnC2, s.Color2);
            tbSpeed.Value = Math.Max(0, Math.Min(400, (int)Math.Round(s.Speed * 100)));
            tbSize.Value = Math.Max(1, Math.Min(100, s.Size));
            tbAngle.Value = Math.Max(0, Math.Min(359, s.Angle));
            cbFit.SelectedIndex = (int)s.Fit;
            cbBlend.SelectedIndex = (int)s.Blend;
            chkFH.Checked = s.FlipH; chkFV.Checked = s.FlipV;
            loading = false;
            UpdateLayerUi();
        }

        static decimal Clamp(int v, NumericUpDown n) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }

        void PropsChanged(object sender, EventArgs e)
        {
            if (loading) return;
            var s = live[sel];
            s.Effect = (string)cbEffect.SelectedItem ?? "Rainbow";
            if (cbCam.SelectedItem != null) s.Device = (string)cbCam.SelectedItem;
            s.RegionX = (int)nX.Value; s.RegionY = (int)nY.Value; s.RegionW = (int)nW.Value; s.RegionH = (int)nH.Value;
            s.Text = tbText.Text;
            s.Speed = tbSpeed.Value / 100.0;
            s.Size = tbSize.Value;
            s.Angle = tbAngle.Value;
            s.Fit = (FitMode)Math.Max(0, cbFit.SelectedIndex);
            s.Blend = (BlendMode)Math.Max(0, cbBlend.SelectedIndex);
            s.FlipH = chkFH.Checked; s.FlipV = chkFV.Checked;
            UpdateLayerUi();
        }

        void OnSourceChanged(object sender, EventArgs e)
        {
            if (loading) return;
            var s = live[sel];
            s.Source = (SourceType)cbSource.SelectedIndex;
            UpdateLayerUi();
            if ((s.Source == SourceType.Video || s.Source == SourceType.Image) && string.IsNullOrEmpty(s.FilePath)) BrowseFile();
            else if (s.Source == SourceType.Camera && string.IsNullOrEmpty(s.Device)) FindCameras();
        }

        void UpdateLayerUi()
        {
            var s = live[sel];
            var t = s.Source;
            Show("effect", t == SourceType.Effect);
            Show("file", t == SourceType.Video || t == SourceType.Image);
            Show("camera", t == SourceType.Camera);
            Show("screen", t == SourceType.Screen);
            Show("text", t == SourceType.Text);
            Show("colors", t == SourceType.Effect || t == SourceType.Text);
            Show("speed", t == SourceType.Effect || t == SourceType.Text || t == SourceType.Image);
            Show("size", t == SourceType.Effect || t == SourceType.Text);
            Show("angle", t == SourceType.Effect);
            Show("fit", t == SourceType.Video || t == SourceType.Camera || t == SourceType.Screen || t == SourceType.Image);
            lblSpeed.Text = (tbSpeed.Value / 100.0).ToString("0.00") + "×";
            lblSize.Text = tbSize.Value.ToString();
            lblAngle.Text = tbAngle.Value + "°";
            UpdateLayerRows();
        }

        void Show(string key, bool vis)
        {
            List<Control> l;
            if (rows.TryGetValue(key, out l)) foreach (var c in l) c.Visible = vis;
        }

        void UpdateLayerRows()
        {
            loading = true;
            for (int i = 0; i < Engine.LayerCount; i++)
            {
                var s = live[i];
                btnLayer[i].Text = (i + 1) + "   " + s.Describe() + "   · " + s.Blend;
                btnLayer[i].BackColor = i == sel ? Theme.Accent : Theme.Button;
                chkEn[i].Checked = s.Enabled;
                tbOpa[i].Value = Math.Max(0, Math.Min(100, s.Opacity));
                lblOpa[i].Text = tbOpa[i].Value + "%";
            }
            loading = false;
        }

        void BrowseFile()
        {
            var s = live[sel];
            using (var d = new OpenFileDialog())
            {
                d.Filter = s.Source == SourceType.Image
                    ? "Images and GIFs|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*"
                    : "Video|*.mp4;*.mov;*.avi;*.mkv;*.wmv;*.webm;*.m4v;*.mpg;*.mpeg;*.gif|All files|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                s.FilePath = d.FileName;
                tbFile.Text = d.FileName;
                UpdateLayerRows();
            }
        }

        void OnDropFile(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            string f = files[0];
            string ext = Path.GetExtension(f).ToLowerInvariant();
            bool img = ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif";
            var s = live[sel];
            s.FilePath = f;
            s.Source = img ? SourceType.Image : SourceType.Video;
            LoadLayer();
            ShowPage(0);
        }

        void FindCameras()
        {
            string ff = FfmpegSource.Find(ffmpegPath);
            if (ff == null) { MessageBox.Show(this, FfmpegMissingText(), "FFmpeg needed"); return; }
            List<string> cams;
            Cursor = Cursors.WaitCursor;
            try { cams = FfmpegSource.ListCameras(ff); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message); return; }
            finally { Cursor = Cursors.Default; }
            cbCam.Items.Clear();
            foreach (var c in cams) cbCam.Items.Add(c);
            if (cams.Count == 0) { MessageBox.Show(this, "No cameras found."); return; }
            int i = cams.IndexOf(live[sel].Device);
            cbCam.SelectedIndex = i >= 0 ? i : 0;
        }

        void PickRegion()
        {
            using (var p = new RegionPicker())
            {
                if (p.ShowDialog(this) != DialogResult.OK) return;
                var s = live[sel];
                s.RegionX = p.Result.X; s.RegionY = p.Result.Y; s.RegionW = p.Result.Width; s.RegionH = p.Result.Height;
                LoadLayer();
            }
        }

        void WholeScreen()
        {
            var b = Screen.FromControl(this).Bounds;
            var s = live[sel];
            s.RegionX = b.X; s.RegionY = b.Y; s.RegionW = b.Width; s.RegionH = b.Height;
            LoadLayer();
        }

        void PickColor(Button b)
        {
            var s = live[sel];
            using (var d = new ColorDialog())
            {
                d.FullOpen = true;
                d.Color = Color.FromArgb(b == btnC1 ? s.Color1 : s.Color2);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                int v = d.Color.ToArgb() | unchecked((int)0xFF000000);
                if (b == btnC1) s.Color1 = v; else s.Color2 = v;
                SetSwatch(b, v);
            }
        }

        void SwapColors()
        {
            var s = live[sel];
            int t = s.Color1; s.Color1 = s.Color2; s.Color2 = t;
            SetSwatch(btnC1, s.Color1); SetSwatch(btnC2, s.Color2);
        }

        static void SetSwatch(Button b, int argb)
        {
            var c = Color.FromArgb(argb);
            b.BackColor = c;
            b.ForeColor = (c.R * 0.3 + c.G * 0.59 + c.B * 0.11) > 140 ? Color.Black : Color.White;
            b.Text = "#" + (argb & 0xFFFFFF).ToString("X6");
        }

        // ============================================================ cues
        void RefreshCues()
        {
            lbCues.BeginUpdate();
            lbCues.Items.Clear();
            for (int i = 0; i < cues.Count; i++) lbCues.Items.Add(i);
            lbCues.EndUpdate();
            LoadCueEditor();
        }

        void DrawCue(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= cues.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool active = e.Index == currentCue;
            Color bg = active ? Theme.Go : selected ? Theme.Accent : Theme.Input;
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            var c = cues[e.Index];
            if (c.Block && !string.IsNullOrEmpty(c.List) && !active && !selected)
                using (var b = new SolidBrush(Theme.Button)) e.Graphics.FillRectangle(b, e.Bounds);
            if (c.Block && e.Index > 0)
                using (var p = new Pen(Theme.Accent, 2)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Top + 1, e.Bounds.Right, e.Bounds.Top + 1);
            var r = e.Bounds; r.X += S(8);
            TextRenderer.DrawText(e.Graphics, (e.Index + 1) + ".", Font, r, Theme.Dim, TextFormatFlags.VerticalCenter);
            r.X += S(36); r.Width -= S(180);
            string label = !string.IsNullOrEmpty(c.List) && c.Block ? c.List + "  ›  " + c.Name : (!string.IsNullOrEmpty(c.List) ? "    " + c.Name : c.Name);
            TextRenderer.DrawText(e.Graphics, label, Font, r, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            var rr = e.Bounds; rr.Width -= S(10);
            int nv = c.Values == null ? 0 : c.Values.Select(v => v.Id).Distinct().Count();
            int nf = c.Fx == null ? 0 : c.Fx.Count;
            string info = (nv > 0 ? nv + " fixt  � " : "") + (nf > 0 ? nf + " fx  � " : "") + "fade " + c.Fade.ToString("0.0") + "s";
            TextRenderer.DrawText(e.Graphics, info, Font, rr, Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        void LoadCueEditor()
        {
            int i = lbCues.SelectedIndex;
            loading = true;
            tbCueName.Enabled = nCueFade.Enabled = i >= 0;
            if (i >= 0)
            {
                tbCueName.Text = cues[i].Name;
                nCueFade.Value = (decimal)Math.Max(0, Math.Min(60, cues[i].Fade));
            }
            else tbCueName.Text = "";
            loading = false;
        }

        void GoNext()
        {
            if (cues.Count == 0) return;
            GoTo(currentCue + 1 >= cues.Count ? 0 : currentCue + 1);
        }

        void GoTo(int idx)
        {
            if (idx < 0 || idx >= cues.Count) return;
            if (cues[idx].Layers != null && cues[idx].Layers.Count > 0)   // cues without matrix data (e.g. from ONYX) leave the matrix alone
            {
                var layers = LayerSettings.CloneList(cues[idx].Layers);
                while (layers.Count < Engine.LayerCount) { var l = new LayerSettings(); l.Name = "Layer " + (layers.Count + 1); layers.Add(l); }
                engine.Go(layers, cues[idx].Fade);
                live = layers;
            }
            rig.Go(cues, idx, cues[idx].Fade);
            currentCue = idx;
            lbCues.SelectedIndex = idx;
            lbCues.Invalidate();
            LoadLayer();
        }

        void RecordCue()
        {
            var c = new Cue();
            c.Name = "Cue " + (cues.Count + 1);
            c.Fade = (double)nFadeNew.Value;
            c.Layers = LayerSettings.CloneList(live);
            c.Values = rig.Snapshot(null);
            lock (rig.Lock) c.Fx = rig.ProgFx.Select(f => f.Clone()).ToList();
            int at = Math.Min(cues.Count, currentCue + 1);
            cues.Insert(at, c);
            currentCue = at;
            RefreshCues();
            lbCues.SelectedIndex = at;
        }

        void UpdateCue()
        {
            int i = lbCues.SelectedIndex;
            if (i < 0) return;
            var c = cues[i];
            c.Layers = LayerSettings.CloneList(live);
            // merge the programmer into the cue (like Update on a console)
            if (c.Values == null) c.Values = new List<FixVal>();
            foreach (var v in rig.Snapshot(null))
            {
                c.Values.RemoveAll(o => o.Id == v.Id && o.Attr == v.Attr);
                c.Values.Add(v);
            }
            if (c.Fx == null) c.Fx = new List<FxDef>();
            lock (rig.Lock)
                foreach (var fx in rig.ProgFx)
                {
                    c.Fx.RemoveAll(o => o.Type == fx.Type && o.Ids.SequenceEqual(fx.Ids));
                    c.Fx.Add(fx.Clone());
                }
            lbCues.Invalidate();
        }

        void ReleaseCues()
        {
            rig.ReleasePlayback(2);
            currentCue = -1;
            lbCues.Invalidate();
        }

        void DeleteCue()
        {
            int i = lbCues.SelectedIndex;
            if (i < 0) return;
            if (MessageBox.Show(this, "Delete \"" + cues[i].Name + "\"?", "Delete cue", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            cues.RemoveAt(i);
            if (currentCue == i) currentCue = -1; else if (currentCue > i) currentCue--;
            RefreshCues();
            if (cues.Count > 0) lbCues.SelectedIndex = Math.Min(i, cues.Count - 1);
        }

        void MoveCue(int dir)
        {
            int i = lbCues.SelectedIndex, j = i + dir;
            if (i < 0 || j < 0 || j >= cues.Count) return;
            var t = cues[i]; cues[i] = cues[j]; cues[j] = t;
            if (currentCue == i) currentCue = j; else if (currentCue == j) currentCue = i;
            RefreshCues();
            lbCues.SelectedIndex = j;
        }

        // ============================================================ setup
        void LoadPatchUi(PatchSettings p)
        {
            loading = true;
            nWidth.Value = p.Width; nHeight.Value = p.Height;
            nPX.Value = p.PanelsX; nPY.Value = p.PanelsY;
            cbWiring.SelectedIndex = (int)p.Wiring;
            cbCorner.SelectedIndex = (int)p.StartCorner;
            chkSerp.Checked = p.Serpentine;
            cbOrder.SelectedIndex = (int)p.Order;
            cbProto.SelectedIndex = p.Protocol == Protocol.sACN ? 1 : 0;
            chkMatrixOn.Checked = p.MatrixEnabled;
            chkDdp.Checked = p.MatrixDdp;
            tbDdpIP.Text = p.DdpIP;
            tbIP.Text = p.TargetIP;
            nUni.Value = p.StartUniverse;
            nPPU.Value = p.PixelsPerUniverse;
            tbUniIPs.Text = p.UniverseIPs;
            nGamma.Value = (decimal)p.Gamma;
            nFps.Value = p.Fps;
            cbTest.SelectedIndex = (int)engine.Test;
            loading = false;
            UpdatePatchInfo();
        }

        PatchSettings ReadPatchUi()
        {
            var p = new PatchSettings();
            p.Width = (int)nWidth.Value; p.Height = (int)nHeight.Value;
            p.PanelsX = (int)nPX.Value; p.PanelsY = (int)nPY.Value;
            p.Wiring = (Wiring)cbWiring.SelectedIndex;
            p.StartCorner = (Corner)cbCorner.SelectedIndex;
            p.Serpentine = chkSerp.Checked;
            p.Order = (ColorOrder)cbOrder.SelectedIndex;
            p.Protocol = cbProto.SelectedIndex == 1 ? Protocol.sACN : Protocol.ArtNet;
            p.MatrixEnabled = chkMatrixOn.Checked;
            p.MatrixDdp = chkDdp.Checked;
            p.DdpIP = tbDdpIP.Text.Trim();
            p.TargetIP = tbIP.Text.Trim();
            p.StartUniverse = (int)nUni.Value;
            p.PixelsPerUniverse = (int)nPPU.Value;
            p.UniverseIPs = tbUniIPs.Text;
            p.Gamma = (double)nGamma.Value;
            p.Fps = (int)nFps.Value;
            return p;
        }

        void UpdatePatchInfo()
        {
            if (loading || lblPatchInfo == null) return;
            var p = ReadPatchUi();
            string txt = p.PixelCount + " pixels  ·  " + (p.PixelCount * 3) + " channels\n";
            if (p.Width % p.PanelsX != 0 || p.Height % p.PanelsY != 0)
                txt += "⚠ Size must divide evenly into the panel grid\n";
            else if (p.PanelsX * p.PanelsY > 1)
                txt += (p.PanelsX * p.PanelsY) + " panels of " + (p.Width / p.PanelsX) + " × " + (p.Height / p.PanelsY) + "\n";
            if (!p.MatrixEnabled)
                txt += "Matrix output is off (layers still drive pixel-mapped fixtures).";
            else if (p.MatrixDdp)
                txt += "Matrix: DDP → " + (p.DdpIP == "" ? "(set an IP)" : p.DdpIP) + ":4048 — no universes needed";
            else
            {
                int u = p.UniverseCount, first = p.StartUniverse;
                if (p.Protocol == Protocol.sACN && first < 1) first = 1;
                txt += u + " universe" + (u == 1 ? "" : "s") + ":  " + first + (u > 1 ? " – " + (first + u - 1) : "") +
                       "  (" + p.PixelsPerUniverse + " px each)\n";
                if (u > PatchSettings.MaxUniverses) txt += "⚠ Too many universes (max " + PatchSettings.MaxUniverses + ")";
                else if (p.Protocol == Protocol.ArtNet) txt += "Art-Net → " + (p.TargetIP == "" ? "(set an IP)" : p.TargetIP) + ":6454";
                else txt += "sACN → " + (p.TargetIP == "" ? "multicast 239.255.x.x" : p.TargetIP) + ":5568";
            }
            lblPatchInfo.Text = txt;
        }

        void ApplyPatch()
        {
            var p = ReadPatchUi();
            if (p.Width % p.PanelsX != 0 || p.Height % p.PanelsY != 0)
            { MessageBox.Show(this, "Width and height must divide evenly by the number of panels."); return; }
            if (p.MatrixEnabled && !p.MatrixDdp && p.UniverseCount > PatchSettings.MaxUniverses)
            { MessageBox.Show(this, "That needs " + p.UniverseCount + " universes; the limit is " + PatchSettings.MaxUniverses + "."); return; }
            if (p.Protocol == Protocol.sACN && p.StartUniverse < 1) { p.StartUniverse = 1; nUni.Value = 1; }
            engine.SetPatch(p);
            UpdatePatchInfo();
        }

        void UpdateFfmpegLabel()
        {
            string f = FfmpegSource.Find(ffmpegPath);
            if (f != null) { lblFfmpeg.Text = "✔ Using " + f; lblFfmpeg.ForeColor = Color.FromArgb(90, 200, 120); }
            else { lblFfmpeg.Text = FfmpegMissingText(); lblFfmpeg.ForeColor = Color.FromArgb(255, 170, 60); }
        }

        static string FfmpegMissingText()
        {
            return "FFmpeg not found. Video files and cameras need it (effects, images, text and screen capture don't). " +
                   "Install it with:  winget install Gyan.FFmpeg   then restart Beamline, or browse to ffmpeg.exe above.";
        }

        // ============================================================ master / status
        void SetBlackout(bool on)
        {
            engine.Blackout = on;
            btnBlackout.BackColor = on ? Theme.Danger : Theme.Button;
            btnBlackout.Text = on ? "BLACKOUT ON" : "BLACKOUT";
        }

        void OnTick(object sender, EventArgs e)
        {
            int w, h;
            var px = engine.GetPreview(out w, out h);
            view.SetFrame(px, w, h);
            if (tick % 2 == 0) fixView.Invalidate();
            if (++tick % 8 != 0) return;
            var p = engine.Patch;
            string st = engine.Fps.ToString("0") + " fps  ·  " + (p.Protocol == Protocol.sACN ? "sACN" : "Art-Net") +
                        "  ·  " + engine.UniversesSent + " univ out";
            st += "  ·  " + engine.PacketsSent + " packets";
            int pc = rig.ProgCount, fxc;
            lock (rig.Lock) fxc = rig.ProgFx.Count;
            lblProg.Text = "Programmer: " + pc + " value" + (pc == 1 ? "" : "s") + (fxc > 0 ? ", " + fxc + " FX" : "") +
                           (rig.Highlight ? "  ·  HIGHLIGHT" : "") + (currentCue >= 0 ? "  ·  playing cue " + (currentCue + 1) : "");
            if (!engine.OutputEnabled) st += "  ·  output off";
            if (engine.Test != TestPattern.Off) st += "  ·  TEST PATTERN";
            if (!string.IsNullOrEmpty(engine.OutputStatus)) st += "  ·  ⚠ " + engine.OutputStatus;
            lblStatus.Text = st;
            string ls = engine.LayerStatus[sel];
            lblLayerStatus.Text = string.IsNullOrEmpty(ls) || ls == "Playing" ? "" : ls;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Space && !IsTyping()) { GoNext(); return true; }
            if (keyData == (Keys.Control | Keys.B)) { SetBlackout(!engine.Blackout); return true; }
            if (keyData == (Keys.Control | Keys.S)) { SaveShow(false); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        bool IsTyping()
        {
            Control c = ActiveControl;
            while (c is ContainerControl && ((ContainerControl)c).ActiveControl != null) c = ((ContainerControl)c).ActiveControl;
            return c is TextBoxBase || c is NumericUpDown || c is UpDownBase;
        }

        // ============================================================ show files
        static ShowFile LoadShowFile(string path)
        {
            var xs = new XmlSerializer(typeof(ShowFile));
            using (var f = File.OpenRead(path)) return (ShowFile)xs.Deserialize(f);
        }

        ShowFile CaptureShow()
        {
            var s = new ShowFile();
            s.Patch = engine.Patch;
            s.Layers = LayerSettings.CloneList(live);
            s.Cues = cues;
            s.Master = tbMaster.Value;
            s.FfmpegPath = ffmpegPath;
            lock (rig.Lock)
            {
                s.Fixtures = rig.Fixtures.Select(f => f.Clone()).ToList();
                // carry every non-built-in type the patch uses, so the show opens on another PC
                s.Types = rig.Fixtures.Where(f => f.T != null && !f.T.BuiltIn).Select(f => f.T).Distinct().ToList();
            }
            s.Groups = groups;
            s.Presets = presets;
            return s;
        }

        void ApplyRigFromShow(ShowFile s)
        {
            Library.Merge(s.Types);
            lock (rig.Lock)
            {
                rig.Fixtures = s.Fixtures ?? new List<Fixture>();
                rig.Resolve();
                rig.Prog.Clear(); rig.ProgFx.Clear();
            }
            rig.Selection = new List<int>();
            rig.ReleasePlayback(0);
            groups = s.Groups ?? new List<Group>();
            presets = s.Presets ?? new List<Preset>();
        }

        static Label PaneTitle(string t)
        {
            var l = new Label(); l.Text = t; l.Dock = DockStyle.Top; l.Height = S(22);
            l.ForeColor = Theme.Dim; l.BackColor = Theme.Panel; l.Padding = new Padding(S(8), S(4), 0, 0);
            l.Font = new Font("Segoe UI Semibold", 8f);
            return l;
        }

        void Save(string path)
        {
            var xs = new XmlSerializer(typeof(ShowFile));
            string tmp = path + ".tmp";
            using (var f = File.Create(tmp)) xs.Serialize(f, CaptureShow());
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        void SaveShow(bool askPath)
        {
            if (askPath || showPath == null)
            {
                using (var d = new SaveFileDialog())
                {
                    d.Filter = "Beamline show|*.beamline|All files|*.*";
                    d.FileName = "My show.beamline";
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    showPath = d.FileName;
                }
            }
            try { Save(showPath); Text = "Beamline — " + Path.GetFileName(showPath); }
            catch (Exception ex) { MessageBox.Show(this, "Save failed: " + ex.Message); }
        }

        void OpenShow()
        {
            using (var d = new OpenFileDialog())
            {
                d.Filter = "Beamline show|*.beamline;*.lgshow;*.xml|All files|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                ShowFile s;
                try { s = LoadShowFile(d.FileName); }
                catch (Exception ex) { MessageBox.Show(this, "Couldn't open show: " + ex.Message); return; }
                ApplyShow(s, d.FileName);
            }
        }

        void ApplyShow(ShowFile s, string path)
        {
            {
                NormalizeLayers(s);
                showPath = path;
                if (path != null) Text = "Beamline — " + Path.GetFileName(showPath);
                engine.SetPatch(s.Patch);
                engine.Go(s.Layers, 0);
                live = s.Layers;
                cues = s.Cues ?? new List<Cue>();
                currentCue = -1;
                tbMaster.Value = Math.Max(0, Math.Min(100, s.Master));
                tbFfmpeg.Text = s.FfmpegPath ?? "";
                ApplyRigFromShow(s);
                LoadPatchUi(engine.Patch);
                SelectLayer(0);
                RefreshCues();
                RebuildGroups();
                RefreshPatchList();
                SetSelection(new List<int>());
            }
        }

        static void NormalizeLayers(ShowFile s)
        {
            if (s.Patch == null) s.Patch = new PatchSettings();
            s.Patch.Sanitize();
            if (s.Layers == null) s.Layers = new List<LayerSettings>();
            while (s.Layers.Count < Engine.LayerCount)
            {
                var l = new LayerSettings(); l.Name = "Layer " + (s.Layers.Count + 1);
                l.Blend = s.Layers.Count == 0 ? BlendMode.Normal : BlendMode.Add;
                s.Layers.Add(l);
            }
            if (s.Layers.Count > Engine.LayerCount) s.Layers.RemoveRange(Engine.LayerCount, s.Layers.Count - Engine.LayerCount);
        }

        static ShowFile DemoShow()
        {
            var s = new ShowFile();
            s.Layers = LayerSettings.Defaults();
            var c1 = LayerSettings.Defaults();                  // Plasma
            var c2 = LayerSettings.Defaults();
            c2[0].Effect = "Rainbow"; c2[0].Angle = 30;
            c2[1].Source = SourceType.Effect; c2[1].Effect = "Sparkle"; c2[1].Color1 = unchecked((int)0xFFFFFFFF); c2[1].Color2 = 0; c2[1].Size = 30;
            var c3 = LayerSettings.Defaults();
            c3[0].Effect = "Fire"; c3[0].FlipV = false;
            var c4 = LayerSettings.Defaults();
            c4[0].Effect = "Clouds"; c4[0].Color1 = unchecked((int)0xFF00D0FF); c4[0].Color2 = unchecked((int)0xFF100040); c4[0].Speed = 0.6;
            c4[1].Source = SourceType.Text; c4[1].Text = "BEAMLINE"; c4[1].Color1 = unchecked((int)0xFFFFFFFF); c4[1].Color2 = 0; c4[1].Blend = BlendMode.Lighten;
            var c5 = LayerSettings.Defaults();
            c5[0].Effect = "Bars"; c5[0].Color1 = unchecked((int)0xFFFF0040); c5[0].Color2 = unchecked((int)0xFF000000); c5[0].Angle = 90; c5[0].Speed = 2;
            c5[1].Source = SourceType.Effect; c5[1].Effect = "Rings"; c5[1].Color1 = unchecked((int)0xFF0060FF); c5[1].Color2 = 0;

            AddCue(s, "Plasma", 2, c1);
            AddCue(s, "Rainbow sparkle", 2, c2);
            AddCue(s, "Fire", 1.5, c3);
            AddCue(s, "Clouds + text", 3, c4);
            AddCue(s, "Bars + rings", 0.5, c5);
            return s;
        }

        static void AddCue(ShowFile s, string name, double fade, List<LayerSettings> layers)
        {
            var c = new Cue(); c.Name = name; c.Fade = fade; c.Layers = layers; s.Cues.Add(c);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            timer.Stop();
            try { Save(autoPath); } catch { }
            engine.Dispose();
            base.OnFormClosing(e);
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
            Application.ThreadException += (s, e) => MessageBox.Show(e.Exception.ToString(), "Beamline error");
            Application.Run(new MainForm());
        }
    }
}
