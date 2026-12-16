using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Beamline
{
    // Cross-platform main window. Same layout as the Windows build: top bar, fixtures + LED matrix on the left,
    // Program / Layers / Cues / Patch / Setup tabs on the right.
    partial class MainWindow : Window
    {
        Engine engine;
        Rig rig;
        List<LayerSettings> live;
        List<Cue> cues = new List<Cue>();
        List<Group> groups = new List<Group>();
        List<Preset> presets = new List<Preset>();
        int sel = 0, currentCue = -1;
        bool loading;
        string showPath;
        string ffmpegPath = "";

        LedView view;
        FixtureView fixView;
        TextBlock lblStatus, lblMaster;
        Slider tbMaster;
        Button btnBlackout;
        CheckBox chkOutput;
        Control[] pages; Button[] tabs;
        DispatcherTimer timer;
        int tick;
        bool closing;

        public MainWindow()
        {
            Title = "Beamline " + AppInfo.Display;
            Width = 1360; Height = 860; MinWidth = 1000; MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Pal.B(Pal.Bg);
            Styles.Add(Pal.MakeStyles());

            ShowFile show = ShowIO.LoadAutosave() ?? ShowIO.Demo();
            ShowIO.Normalize(show);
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
            engine.Master = (int)tbMaster.Value;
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
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            timer.Tick += OnTick;
            timer.Start();

            AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            Closing += OnClosing;
        }

        // ============================================================ layout
        void BuildUi()
        {
            view = new LedView();
            DragDrop.SetAllowDrop(view, true);
            view.AddHandler(DragDrop.DragOverEvent, (s, e) => { e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None; });
            view.AddHandler(DragDrop.DropEvent, OnDropFile);

            fixView = new FixtureView { Rig = rig };
            fixView.SelectionChanged = ids => SetSelection(ids);

            // ---- right side: tab buttons + pages
            string[] names = { "Program", "Layers", "Cues", "Patch", "Setup" };
            tabs = new Button[names.Length];
            var tabBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                tabs[i] = Ui.Btn(names[i], () => ShowPage(idx));
                tabs[i].Width = 96; tabs[i].Height = 32; tabs[i].HorizontalContentAlignment = HorizontalAlignment.Center;
                tabBar.Children.Add(tabs[i]);
            }
            pages = new Control[] { Scroll(BuildProgramPage()), Scroll(BuildLayersPage()), Scroll(BuildCuesPage()), Scroll(BuildPatchPage()), Scroll(BuildSetupPage()) };
            var host = new Panel();
            foreach (var p in pages) host.Children.Add(p);
            var right = new DockPanel { Width = 540, Background = Pal.B(Pal.Panel) };
            DockPanel.SetDock(tabBar, Dock.Top);
            right.Children.Add(tabBar);
            right.Children.Add(host);
            var rightWrap = new Border { Child = right, Padding = new Thickness(8, 0, 4, 4), Background = Pal.B(Pal.Panel) };

            // ---- top bar
            var top = new Border { Background = Pal.B(Pal.Panel), Height = 52 };
            var topInner = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 10, 8, 0) };
            topInner.Children.Add(Ui.Btn("Open…", () => OpenShow()));
            topInner.Children.Add(Ui.Btn("Save", () => SaveShow(false)));
            topInner.Children.Add(Ui.Btn("Save as…", () => SaveShow(true)));
            topInner.Children.Add(new Border { Width = 16 });
            btnBlackout = Ui.Btn("BLACKOUT", () => SetBlackout(!engine.Blackout));
            btnBlackout.FontWeight = FontWeight.Bold;
            topInner.Children.Add(btnBlackout);
            topInner.Children.Add(new Border { Width = 8 });
            topInner.Children.Add(Ui.Lbl("Master"));
            tbMaster = Ui.Slider(0, 100, 180);
            tbMaster.PropertyChanged += (s, e) =>
            {
                if (e.Property != Slider.ValueProperty || lblMaster == null) return;
                engine.Master = (int)Math.Round(tbMaster.Value);
                lblMaster.Text = engine.Master + "%";
            };
            topInner.Children.Add(tbMaster);
            lblMaster = Ui.Lbl("100%"); lblMaster.Width = 44;
            topInner.Children.Add(lblMaster);
            chkOutput = Ui.Check("Output live", true);
            chkOutput.IsCheckedChanged += (s, e) => engine.OutputEnabled = chkOutput.IsChecked == true;
            topInner.Children.Add(chkOutput);
            topInner.Children.Add(new Border { Width = 8 });
            lblStatus = Ui.Lbl("", Pal.B(Pal.Dim));
            topInner.Children.Add(lblStatus);
            top.Child = topInner;

            // ---- left: fixtures above, LED matrix below, draggable split
            var left = new Grid { RowDefinitions = new RowDefinitions("55*,5,45*") };
            var fixPane = new DockPanel();
            var t1 = PaneTitle("FIXTURES"); DockPanel.SetDock(t1, Dock.Top);
            fixPane.Children.Add(t1); fixPane.Children.Add(fixView);
            var ledPane = new DockPanel();
            var t2 = PaneTitle("LED MATRIX   (drop video / image files here)"); DockPanel.SetDock(t2, Dock.Top);
            ledPane.Children.Add(t2); ledPane.Children.Add(view);
            var splitter = new GridSplitter { Background = Pal.B(Pal.Border), ResizeDirection = GridResizeDirection.Rows };
            Grid.SetRow(fixPane, 0); Grid.SetRow(splitter, 1); Grid.SetRow(ledPane, 2);
            left.Children.Add(fixPane); left.Children.Add(splitter); left.Children.Add(ledPane);

            var root = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(rightWrap, Dock.Right);
            root.Children.Add(top);
            root.Children.Add(rightWrap);
            root.Children.Add(left);
            Content = root;
        }

        static ScrollViewer Scroll(Control c)
        {
            return new ScrollViewer { Content = c, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 12, 10) };
        }

        static Control PaneTitle(string t)
        {
            return new Border
            {
                Background = Pal.B(Pal.Panel), Height = 22, Padding = new Thickness(8, 4, 0, 0),
                Child = new TextBlock { Text = t, FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Pal.B(Pal.Dim) },
            };
        }

        void ShowPage(int i)
        {
            for (int k = 0; k < pages.Length; k++)
            {
                pages[k].IsVisible = k == i;
                tabs[k].Background = Pal.B(k == i ? Pal.Accent : Pal.Button);
            }
        }

        // ============================================================ master / status
        void SetBlackout(bool on)
        {
            engine.Blackout = on;
            btnBlackout.Background = Pal.B(on ? Pal.Danger : Pal.Button);
            btnBlackout.Content = on ? "BLACKOUT ON" : "BLACKOUT";
        }

        void OnTick(object sender, EventArgs e)
        {
            int w, h;
            var px = engine.GetPreview(out w, out h);
            if (px != null) view.SetFrame(px, w, h);
            if (tick % 2 == 0) fixView.InvalidateVisual();
            if (++tick % 8 != 0) return;
            var p = engine.Patch;
            string st = engine.Fps.ToString("0") + " fps  ·  " + (p.Protocol == Protocol.sACN ? "sACN" : "Art-Net") +
                        "  ·  " + engine.UniversesSent + " univ out  ·  " + engine.PacketsSent + " packets";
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

        // Space = GO, Ctrl/Cmd+B = blackout, Ctrl/Cmd+S = save
        void OnKey(object sender, KeyEventArgs e)
        {
            bool cmd = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
            var focused = FocusManager?.GetFocusedElement();
            bool typing = focused is TextBox || focused is NumericUpDown;
            if (e.Key == Key.Space && !cmd && !typing) { GoNext(); e.Handled = true; }
            else if (cmd && e.Key == Key.B) { SetBlackout(!engine.Blackout); e.Handled = true; }
            else if (cmd && e.Key == Key.S) { SaveShow(false); e.Handled = true; }
        }

        // ============================================================ show files
        ShowFile CaptureShow()
        {
            var s = new ShowFile();
            s.Patch = engine.Patch;
            s.Layers = LayerSettings.CloneList(live);
            s.Cues = cues;
            s.Master = (int)Math.Round(tbMaster.Value);
            s.FfmpegPath = ffmpegPath;
            lock (rig.Lock)
            {
                s.Fixtures = rig.Fixtures.Select(f => f.Clone()).ToList();
                // carry every non-built-in type the patch uses, so the show opens on another computer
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

        async void SaveShow(bool askPath)
        {
            if (askPath || showPath == null)
            {
                string p = await Dialogs.SaveFile(this, "Save show", "My show.beamline", "Beamline show", "beamline");
                if (p == null) return;
                showPath = p;
            }
            try { ShowIO.Save(showPath, CaptureShow()); Title = "Beamline — " + Path.GetFileName(showPath); }
            catch (Exception ex) { await Dialogs.Message(this, "Save failed: " + ex.Message); }
        }

        async void OpenShow()
        {
            string p = await Dialogs.OpenFile(this, "Open show", "Beamline show", "*.beamline", "*.lgshow", "*.xml");
            if (p == null) return;
            ShowFile s;
            try { s = ShowIO.Load(p); }
            catch (Exception ex) { await Dialogs.Message(this, "Couldn't open show: " + ex.Message); return; }
            ApplyShow(s, p);
        }

        void ApplyShow(ShowFile s, string path)
        {
            ShowIO.Normalize(s);
            showPath = path;
            if (path != null) Title = "Beamline — " + Path.GetFileName(showPath);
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

        void OnClosing(object sender, WindowClosingEventArgs e)
        {
            if (closing) return;
            closing = true;
            timer.Stop();
            try { ShowIO.Save(AppPaths.AutoShow, CaptureShow()); } catch { }
            engine.Dispose();
        }
    }
}
