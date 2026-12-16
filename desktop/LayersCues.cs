using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Beamline
{
    // Layers tab (what the LED matrix plays) and Cues tab (record / GO playback).
    partial class MainWindow
    {
        readonly CheckBox[] chkEn = new CheckBox[Engine.LayerCount];
        readonly Button[] btnLayer = new Button[Engine.LayerCount];
        readonly Slider[] tbOpa = new Slider[Engine.LayerCount];
        readonly TextBlock[] lblOpa = new TextBlock[Engine.LayerCount];
        TextBlock lblLayerTitle, lblLayerStatus, lblSpeed, lblSize, lblAngle;
        ComboBox cbSource, cbEffect, cbBlend, cbFit, cbCam;
        TextBox tbFile, tbText;
        NumericUpDown nX, nY, nW, nH;
        Button btnC1, btnC2;
        Slider tbSpeed, tbSize, tbAngle;
        CheckBox chkFH, chkFV;
        readonly Dictionary<string, List<Control>> rows = new Dictionary<string, List<Control>>();

        ListBox lbCues;
        NumericUpDown nFadeNew, nCueFade;
        TextBox tbCueName;

        void Row(Grid g, string key, string label, Control c)
        {
            List<Control> track = null;
            if (key != null && !rows.TryGetValue(key, out track)) { track = new List<Control>(); rows[key] = track; }
            Ui.AddRow(g, label, c, track);
        }

        static void OnValue(Slider s, Action a) { s.PropertyChanged += (o, e) => { if (e.Property == Slider.ValueProperty) a(); }; }

        // ============================================================ layers
        Control BuildLayersPage()
        {
            var page = new StackPanel { Width = PageW, HorizontalAlignment = HorizontalAlignment.Left };
            page.Children.Add(Ui.Header("Layers  (top of list = bottom of the stack)"));
            for (int i = 0; i < Engine.LayerCount; i++)
            {
                int idx = i;
                chkEn[i] = Ui.Check("");
                chkEn[i].IsCheckedChanged += (s, e) => { if (!loading) live[idx].Enabled = chkEn[idx].IsChecked == true; };
                btnLayer[i] = Ui.Btn("", () => SelectLayer(idx));
                btnLayer[i].Width = 250; btnLayer[i].Height = 30; btnLayer[i].HorizontalContentAlignment = HorizontalAlignment.Left;
                tbOpa[i] = Ui.Slider(0, 100, 100);
                OnValue(tbOpa[i], () =>
                {
                    lblOpa[idx].Text = Math.Round(tbOpa[idx].Value) + "%";
                    if (!loading) live[idx].Opacity = (int)Math.Round(tbOpa[idx].Value);
                });
                lblOpa[i] = Ui.Lbl("100%"); lblOpa[i].Width = 40;
                page.Children.Add(Ui.Row(chkEn[i], btnLayer[i], tbOpa[i], lblOpa[i]));
            }

            lblLayerTitle = Ui.Header("Layer 1");
            page.Children.Add(lblLayerTitle);
            var g = Ui.Form();
            cbSource = Ui.Combo(Enum.GetNames(typeof(SourceType)));
            cbSource.SelectionChanged += (s, e) => OnSourceChanged();
            Row(g, null, "Source", cbSource);
            cbEffect = Ui.Combo(EffectSource.Names);
            cbEffect.SelectionChanged += (s, e) => PropsChanged();
            Row(g, "effect", "Effect", cbEffect);
            tbFile = Ui.Txt(250); tbFile.IsReadOnly = true;
            Row(g, "file", "File", Ui.Row(tbFile, Ui.Btn("Browse…", () => BrowseFile())));
            cbCam = Ui.Combo(new string[0], 250);
            cbCam.SelectionChanged += (s, e) => PropsChanged();
            Row(g, "camera", "Camera", Ui.Row(cbCam, Ui.Btn("Find", () => FindCameras())));
            nX = Ui.Num(-20000, 20000, 90); nY = Ui.Num(-20000, 20000, 90);
            nW = Ui.Num(1, 20000, 90); nH = Ui.Num(1, 20000, 90);
            foreach (var n in new[] { nX, nY, nW, nH }) n.ValueChanged += (s, e) => PropsChanged();
            Row(g, "screen", "Region", new WrapPanel { Children = { Ui.Lbl("X"), nX, Ui.Lbl("Y"), nY, Ui.Lbl("W"), nW, Ui.Lbl("H"), nH }, MaxWidth = 360 });
            tbText = Ui.Txt(300);
            tbText.TextChanged += (s, e) => PropsChanged();
            Row(g, "text", "Text", tbText);
            btnC1 = Ui.Btn("", () => PickLayerColor(true)); btnC1.Width = 90; btnC1.Height = 28;
            btnC2 = Ui.Btn("", () => PickLayerColor(false)); btnC2.Width = 90; btnC2.Height = 28;
            Row(g, "colors", "Colors", Ui.Row(btnC1, btnC2, Ui.Btn("Swap", () => SwapColors())));
            tbSpeed = Ui.Slider(0, 400); OnValue(tbSpeed, PropsChanged); lblSpeed = Ui.Lbl("");
            Row(g, "speed", "Speed", Ui.Row(tbSpeed, lblSpeed));
            tbSize = Ui.Slider(1, 100); OnValue(tbSize, PropsChanged); lblSize = Ui.Lbl("");
            Row(g, "size", "Size", Ui.Row(tbSize, lblSize));
            tbAngle = Ui.Slider(0, 359); OnValue(tbAngle, PropsChanged); lblAngle = Ui.Lbl("");
            Row(g, "angle", "Angle", Ui.Row(tbAngle, lblAngle));
            cbFit = Ui.Combo(Enum.GetNames(typeof(FitMode)));
            cbFit.SelectionChanged += (s, e) => PropsChanged();
            Row(g, "fit", "Fit", cbFit);
            cbBlend = Ui.Combo(Enum.GetNames(typeof(BlendMode)));
            cbBlend.SelectionChanged += (s, e) => PropsChanged();
            Row(g, null, "Blend", cbBlend);
            chkFH = Ui.Check("Flip horizontal"); chkFV = Ui.Check("Flip vertical");
            chkFH.IsCheckedChanged += (s, e) => PropsChanged(); chkFV.IsCheckedChanged += (s, e) => PropsChanged();
            Row(g, null, "", Ui.Row(chkFH, chkFV));
            lblLayerStatus = new TextBlock { Foreground = Pal.B(Pal.Warn), TextWrapping = TextWrapping.Wrap, MaxWidth = 340, Margin = new Thickness(0, 2, 0, 4) };
            Row(g, null, "", lblLayerStatus);
            page.Children.Add(g);
            page.Children.Add(Ui.Hint("Tip: drag a video or image file onto the preview to load it into the selected layer. " +
                                      "Use blend Add or Screen on upper layers so black areas let lower layers show through.", PageW));
            return page;
        }

        void SelectLayer(int i) { sel = i; LoadLayer(); }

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
            tbSpeed.Value = Math.Max(0, Math.Min(400, Math.Round(s.Speed * 100)));
            tbSize.Value = Math.Max(1, Math.Min(100, s.Size));
            tbAngle.Value = Math.Max(0, Math.Min(359, s.Angle));
            cbFit.SelectedIndex = (int)s.Fit;
            cbBlend.SelectedIndex = (int)s.Blend;
            chkFH.IsChecked = s.FlipH; chkFV.IsChecked = s.FlipV;
            loading = false;
            UpdateLayerUi();
        }

        static decimal Clamp(int v, NumericUpDown n) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }

        void PropsChanged()
        {
            if (loading || cbEffect == null || chkFV == null || lblAngle == null) return;
            var s = live[sel];
            s.Effect = (string)cbEffect.SelectedItem ?? "Rainbow";
            if (cbCam.SelectedItem != null) s.Device = (string)cbCam.SelectedItem;
            s.RegionX = Ui.I(nX.Value); s.RegionY = Ui.I(nY.Value); s.RegionW = Math.Max(1, Ui.I(nW.Value)); s.RegionH = Math.Max(1, Ui.I(nH.Value));
            s.Text = tbText.Text ?? "";
            s.Speed = Math.Round(tbSpeed.Value) / 100.0;
            s.Size = (int)Math.Round(tbSize.Value);
            s.Angle = (int)Math.Round(tbAngle.Value);
            s.Fit = (FitMode)Math.Max(0, cbFit.SelectedIndex);
            s.Blend = (BlendMode)Math.Max(0, cbBlend.SelectedIndex);
            s.FlipH = chkFH.IsChecked == true; s.FlipV = chkFV.IsChecked == true;
            UpdateLayerUi();
        }

        void OnSourceChanged()
        {
            if (loading) return;
            var s = live[sel];
            s.Source = (SourceType)Math.Max(0, cbSource.SelectedIndex);
            UpdateLayerUi();
            if ((s.Source == SourceType.Video || s.Source == SourceType.Image) && string.IsNullOrEmpty(s.FilePath)) BrowseFile();
            else if (s.Source == SourceType.Camera && string.IsNullOrEmpty(s.Device)) FindCameras();
        }

        void UpdateLayerUi()
        {
            if (lblAngle == null) return;
            var t = live[sel].Source;
            ShowRows("effect", t == SourceType.Effect);
            ShowRows("file", t == SourceType.Video || t == SourceType.Image);
            ShowRows("camera", t == SourceType.Camera);
            ShowRows("screen", t == SourceType.Screen && Os.IsWindows);
            ShowRows("text", t == SourceType.Text);
            ShowRows("colors", t == SourceType.Effect || t == SourceType.Text);
            ShowRows("speed", t == SourceType.Effect || t == SourceType.Text || t == SourceType.Image);
            ShowRows("size", t == SourceType.Effect || t == SourceType.Text);
            ShowRows("angle", t == SourceType.Effect);
            ShowRows("fit", t == SourceType.Video || t == SourceType.Camera || t == SourceType.Screen || t == SourceType.Image);
            lblSpeed.Text = (Math.Round(tbSpeed.Value) / 100.0).ToString("0.00") + "×";
            lblSize.Text = Math.Round(tbSize.Value).ToString();
            lblAngle.Text = Math.Round(tbAngle.Value) + "°";
            UpdateLayerRows();
        }

        void ShowRows(string key, bool vis)
        {
            List<Control> l;
            if (rows.TryGetValue(key, out l)) foreach (var c in l) c.IsVisible = vis;
        }

        void UpdateLayerRows()
        {
            loading = true;
            for (int i = 0; i < Engine.LayerCount; i++)
            {
                var s = live[i];
                btnLayer[i].Content = (i + 1) + "   " + s.Describe() + "   · " + s.Blend;
                btnLayer[i].Background = Pal.B(i == sel ? Pal.Accent : Pal.Button);
                chkEn[i].IsChecked = s.Enabled;
                tbOpa[i].Value = Math.Max(0, Math.Min(100, s.Opacity));
                lblOpa[i].Text = Math.Round(tbOpa[i].Value) + "%";
            }
            loading = false;
        }

        async void BrowseFile()
        {
            var s = live[sel];
            string p = s.Source == SourceType.Image
                ? await Dialogs.OpenFile(this, "Choose an image", "Images and GIFs", "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp")
                : await Dialogs.OpenFile(this, "Choose a video", "Video", "*.mp4", "*.mov", "*.avi", "*.mkv", "*.wmv", "*.webm", "*.m4v", "*.mpg", "*.mpeg", "*.gif");
            if (p == null) return;
            s.FilePath = p;
            tbFile.Text = p;
            UpdateLayerRows();
        }

        void OnDropFile(object sender, DragEventArgs e)
        {
            var files = e.Data.GetFiles();
            var first = files?.FirstOrDefault();
            string f = first?.TryGetLocalPath();
            if (f == null) return;
            string ext = Path.GetExtension(f).ToLowerInvariant();
            bool img = ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".webp";
            var s = live[sel];
            s.FilePath = f;
            s.Source = img ? SourceType.Image : SourceType.Video;
            LoadLayer();
            ShowPage(1);
        }

        async void FindCameras()
        {
            string ff = FfmpegSource.Find(ffmpegPath);
            if (ff == null) { await Dialogs.Message(this, FfmpegMissingText(), "FFmpeg needed"); return; }
            List<string> cams;
            Cursor = new Cursor(StandardCursorType.Wait);
            try { cams = await System.Threading.Tasks.Task.Run(() => FfmpegSource.ListCameras(ff)); }
            catch (Exception ex) { await Dialogs.Message(this, ex.Message); return; }
            finally { Cursor = Cursor.Default; }
            cbCam.Items.Clear();
            foreach (var c in cams) cbCam.Items.Add(c);
            if (cams.Count == 0)
            {
                await Dialogs.Message(this, Os.IsMac ? "No cameras found. If macOS asked for camera access, allow it in System Settings › Privacy & Security, then try again."
                                                     : "No cameras found.");
                return;
            }
            int i = cams.IndexOf(live[sel].Device);
            cbCam.SelectedIndex = i >= 0 ? i : 0;
        }

        async void PickLayerColor(bool first)
        {
            var s = live[sel];
            var c = await Dialogs.PickColor(this, Pal.FromArgb(first ? s.Color1 : s.Color2));
            if (c == null) return;
            int v = Pal.ToArgb(c.Value);
            if (first) s.Color1 = v; else s.Color2 = v;
            SetSwatch(first ? btnC1 : btnC2, v);
        }

        void SwapColors()
        {
            var s = live[sel];
            int t = s.Color1; s.Color1 = s.Color2; s.Color2 = t;
            SetSwatch(btnC1, s.Color1); SetSwatch(btnC2, s.Color2);
        }

        static void SetSwatch(Button b, int argb)
        {
            var c = Pal.FromArgb(argb);
            b.Background = new SolidColorBrush(c);
            b.Foreground = (c.R * 0.3 + c.G * 0.59 + c.B * 0.11) > 140 ? Brushes.Black : Brushes.White;
            b.Content = "#" + (argb & 0xFFFFFF).ToString("X6");
        }

        // ============================================================ cues
        Control BuildCuesPage()
        {
            var page = new StackPanel { Width = PageW, HorizontalAlignment = HorizontalAlignment.Left };
            page.Children.Add(Ui.Header("Playback"));
            var goBtn = Ui.Btn("GO  ▶", () => GoNext());
            goBtn.Width = 300; goBtn.Height = 64; goBtn.Background = Pal.B(Pal.Go); goBtn.FontSize = 22; goBtn.FontWeight = FontWeight.Bold;
            goBtn.HorizontalContentAlignment = HorizontalAlignment.Center; goBtn.VerticalContentAlignment = VerticalAlignment.Center;
            var back = Ui.Btn("◀ Back", () => GoTo(currentCue - 1));
            back.Width = 120; back.Height = 64; back.HorizontalContentAlignment = HorizontalAlignment.Center; back.VerticalContentAlignment = VerticalAlignment.Center;
            page.Children.Add(Ui.Row(goBtn, back));
            page.Children.Add(Ui.Hint("Space = GO, " + AddKey + "+B = blackout. Double-click a cue to jump to it.", PageW));

            lbCues = new ListBox { Width = 460, Height = 300, Background = Pal.B(Pal.Input), HorizontalAlignment = HorizontalAlignment.Left };
            lbCues.DoubleTapped += (s, e) => { if (lbCues.SelectedIndex >= 0) GoTo(lbCues.SelectedIndex); };
            lbCues.SelectionChanged += (s, e) => LoadCueEditor();
            page.Children.Add(lbCues);

            nFadeNew = Ui.Num(0, 60, 90, 2.0m, 1);
            page.Children.Add(new WrapPanel
            {
                Children =
                {
                    Ui.Btn("● Record new", () => RecordCue()), Ui.Btn("Update", () => UpdateCue()), Ui.Btn("Delete", () => DeleteCue()),
                    Ui.Btn("Release", () => ReleaseCues()), Ui.Btn("▲", () => MoveCue(-1)), Ui.Btn("▼", () => MoveCue(1)),
                },
                Margin = new Thickness(0, 6, 0, 0),
            });
            page.Children.Add(Ui.Row(Ui.Lbl("Fade for new cues (s)"), nFadeNew));

            page.Children.Add(Ui.Header("Selected cue"));
            var g = Ui.Form();
            tbCueName = Ui.Txt(260);
            tbCueName.TextChanged += (s, e) =>
            {
                int i = lbCues.SelectedIndex;
                if (loading || i < 0) return;
                cues[i].Name = tbCueName.Text ?? ""; UpdateCueItem(i);
            };
            Ui.AddRow(g, "Name", tbCueName);
            nCueFade = Ui.Num(0, 60, 90, 2.0m, 1);
            nCueFade.ValueChanged += (s, e) =>
            {
                int i = lbCues.SelectedIndex;
                if (loading || i < 0) return;
                cues[i].Fade = Ui.D(nCueFade.Value); UpdateCueItem(i);
            };
            Ui.AddRow(g, "Fade (s)", nCueFade);
            page.Children.Add(g);
            page.Children.Add(Ui.Hint("Record new stores everything on all 4 layers plus the programmer as a cue. Update merges what's live now " +
                                      "into the selected cue. GO crossfades to the next cue using its fade time.", PageW));
            return page;
        }

        Control CueRow(int i)
        {
            var c = cues[i];
            bool active = i == currentCue;
            string label = !string.IsNullOrEmpty(c.List) && c.Block ? c.List + "  ›  " + c.Name : (!string.IsNullOrEmpty(c.List) ? "    " + c.Name : c.Name);
            int nv = c.Values == null ? 0 : c.Values.Select(v => v.Id).Distinct().Count();
            int nf = c.Fx == null ? 0 : c.Fx.Count;
            string info = (nv > 0 ? nv + " fixt  · " : "") + (nf > 0 ? nf + " fx  · " : "") + "fade " + c.Fade.ToString("0.0") + "s";
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*,Auto"), Height = 22 };
            var n = new TextBlock { Text = (i + 1) + ".", Foreground = Pal.B(Pal.Dim), VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Text = label, Foreground = Pal.B(Pal.Text), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var r = new TextBlock { Text = info, Foreground = Pal.B(Pal.Dim), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(t, 1); Grid.SetColumn(r, 2);
            g.Children.Add(n); g.Children.Add(t); g.Children.Add(r);
            var item = new ListBoxItem { Content = g, Padding = new Thickness(8, 2) };
            if (active) item.Background = Pal.B(Pal.Go);
            else if (c.Block && !string.IsNullOrEmpty(c.List)) item.Background = Pal.B(Pal.Button);
            if (c.Block && i > 0) item.BorderBrush = Pal.B(Pal.Accent);
            item.BorderThickness = new Thickness(0, c.Block && i > 0 ? 2 : 0, 0, 0);
            return item;
        }

        void RefreshCues()
        {
            int keep = lbCues.SelectedIndex;
            loading = true;
            lbCues.Items.Clear();
            for (int i = 0; i < cues.Count; i++) lbCues.Items.Add(CueRow(i));
            if (keep >= 0 && keep < cues.Count) lbCues.SelectedIndex = keep;
            loading = false;
            LoadCueEditor();
        }

        void UpdateCueItem(int i)
        {
            if (i < 0 || i >= lbCues.ItemCount) return;
            bool was = loading; loading = true;
            int s = lbCues.SelectedIndex;
            lbCues.Items[i] = CueRow(i);
            lbCues.SelectedIndex = s;
            loading = was;
        }

        void LoadCueEditor()
        {
            if (tbCueName == null) return;
            int i = lbCues.SelectedIndex;
            bool was = loading; loading = true;
            tbCueName.IsEnabled = nCueFade.IsEnabled = i >= 0;
            if (i >= 0 && i < cues.Count)
            {
                tbCueName.Text = cues[i].Name;
                nCueFade.Value = (decimal)Math.Max(0, Math.Min(60, cues[i].Fade));
            }
            else tbCueName.Text = "";
            loading = was;
        }

        void GoNext()
        {
            if (cues.Count == 0) return;
            GoTo(currentCue + 1 >= cues.Count ? 0 : currentCue + 1);
        }

        void GoTo(int idx)
        {
            if (idx < 0 || idx >= cues.Count) return;
            if (cues[idx].Layers != null && cues[idx].Layers.Count > 0)   // cues without matrix data leave the matrix alone
            {
                var layers = LayerSettings.CloneList(cues[idx].Layers);
                while (layers.Count < Engine.LayerCount) layers.Add(new LayerSettings { Name = "Layer " + (layers.Count + 1) });
                engine.Go(layers, cues[idx].Fade);
                live = layers;
            }
            rig.Go(cues, idx, cues[idx].Fade);
            int old = currentCue;
            currentCue = idx;
            UpdateCueItem(old); UpdateCueItem(idx);
            lbCues.SelectedIndex = idx;
            LoadLayer();
        }

        void RecordCue()
        {
            var c = new Cue { Name = "Cue " + (cues.Count + 1), Fade = Ui.D(nFadeNew.Value), Layers = LayerSettings.CloneList(live), Values = rig.Snapshot(null) };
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
            UpdateCueItem(i);
        }

        void ReleaseCues()
        {
            rig.ReleasePlayback(2);
            int old = currentCue;
            currentCue = -1;
            UpdateCueItem(old);
        }

        async void DeleteCue()
        {
            int i = lbCues.SelectedIndex;
            if (i < 0) return;
            if (!await Dialogs.Confirm(this, "Delete \"" + cues[i].Name + "\"?", "Delete cue", "Delete")) return;
            cues.RemoveAt(i);
            if (currentCue == i) currentCue = -1; else if (currentCue > i) currentCue--;
            lbCues.SelectedIndex = -1;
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
    }
}
