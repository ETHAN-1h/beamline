using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Beamline
{
    // Patch tab (fixtures and addresses) and Setup tab (DMX output, LED matrix, test patterns, FFmpeg).
    partial class MainWindow
    {
        ListBox lvFix;
        TextBlock lblPatchSummary;
        List<int> patchRowIds = new List<int>();

        NumericUpDown nWidth, nHeight, nPX, nPY, nUni, nPPU, nFps, nGamma;
        ComboBox cbWiring, cbCorner, cbOrder, cbProto, cbTest;
        CheckBox chkSerp, chkMatrixOn, chkDdp;
        TextBox tbDdpIP, tbIP, tbUniIPs, tbFfmpeg;
        TextBlock lblPatchInfo, lblFfmpeg;

        // ============================================================ patch
        Control BuildPatchPage()
        {
            var page = new StackPanel { Width = PageW, HorizontalAlignment = HorizontalAlignment.Left };
            page.Children.Add(Ui.Header("Fixtures"));
            page.Children.Add(new WrapPanel
            {
                Children =
                {
                    Ui.Btn("Add fixtures…", () => AddFixtures()), Ui.Btn("Edit…", () => EditFixture()),
                    Ui.Btn("Delete", () => DeleteFixtures()), Ui.Btn("Add demo rig", () => AddDemoRig()),
                },
            });
            if (!Os.IsWindows)
                page.Children.Add(Ui.Hint("Importing ONYX shows and patches, and editing fixture types, are in the Windows version for now. " +
                                          "Shows made on Windows (with their fixture types) open here.", PageW));

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("46,120,*,70,56"), Background = Pal.B(Pal.Button), Height = 24, Width = 480, HorizontalAlignment = HorizontalAlignment.Left };
            string[] cols = { "ID", "Name", "Type", "Patch", "Map" };
            for (int i = 0; i < cols.Length; i++)
            {
                var t = new TextBlock { Text = cols[i], Foreground = Pal.B(Pal.Dim), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                Grid.SetColumn(t, i); header.Children.Add(t);
            }
            page.Children.Add(header);
            lvFix = new ListBox { Width = 480, Height = 380, Background = Pal.B(Pal.Input), SelectionMode = SelectionMode.Multiple, HorizontalAlignment = HorizontalAlignment.Left };
            lvFix.DoubleTapped += (s, e) => EditFixture();
            lvFix.SelectionChanged += (s, e) =>
            {
                var ids = PatchSelectedIds();
                if (ids.Count > 0) { rig.Selection = ids; fixView.InvalidateVisual(); }
            };
            page.Children.Add(lvFix);
            lblPatchSummary = Ui.Hint("", PageW);
            page.Children.Add(lblPatchSummary);
            page.Children.Add(Ui.Hint("Patch is Universe.Address (e.g. 5.001). The LED matrix uses its own universes (Setup tab), so put " +
                                      "fixtures on other universes. Map X/Y makes an RGB fixture take its color from that pixel of the matrix " +
                                      "(pixel-mapping video onto fixtures).", PageW));
            return page;
        }

        List<int> PatchSelectedIds()
        {
            var l = new List<int>();
            foreach (var it in lvFix.SelectedItems) { int i = lvFix.Items.IndexOf(it); if (i >= 0 && i < patchRowIds.Count) l.Add(patchRowIds[i]); }
            l.Sort();
            return l;
        }

        void RefreshPatchList()
        {
            if (lvFix == null) return;
            List<Fixture> list;
            lock (rig.Lock) { rig.Resolve(); list = rig.Fixtures.OrderBy(f => f.Id).ToList(); }
            lvFix.Items.Clear();
            patchRowIds = list.Select(f => f.Id).ToList();
            foreach (var f in list)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("46,120,*,70,56") };
                var fg = Pal.B(f.T == null ? Pal.Warn : Pal.Text);
                string[] vals = { f.Id.ToString(), f.Name, f.T != null ? f.T.Key : "⚠ missing: " + f.Type, f.Universe + "." + f.Address.ToString("000"), f.Mapped ? f.MapX + "," + f.MapY : "" };
                for (int i = 0; i < vals.Length; i++)
                {
                    var t = new TextBlock { Text = vals[i], Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 6, 0) };
                    Grid.SetColumn(t, i); g.Children.Add(t);
                }
                lvFix.Items.Add(new ListBoxItem { Content = g, Padding = new Thickness(6, 3) });
            }
            lblPatchSummary.Text = PatchSummary(list);
            fixView.InvalidateVisual();
        }

        string PatchSummary(List<Fixture> list)
        {
            var p = engine.Patch;
            var used = new Dictionary<int, string[]>();
            var conflicts = new List<string>();
            Action<int, int, int, string> claim = (u, start, len, who) =>
            {
                string[] arr;
                if (!used.TryGetValue(u, out arr)) { arr = new string[513]; used[u] = arr; }
                for (int c = start; c < start + len && c <= 512; c++)
                {
                    if (c < 1) continue;
                    if (arr[c] != null && arr[c] != who && conflicts.Count < 6)
                    { string msg = who + " overlaps " + arr[c] + " at " + u + "." + c.ToString("000"); if (!conflicts.Contains(msg)) conflicts.Add(msg); }
                    arr[c] = who;
                }
            };
            if (p.MatrixEnabled && !p.MatrixDdp)
            {
                int total = p.PixelCount * 3, chPer = p.PixelsPerUniverse * 3;
                for (int off = 0, k = 0; off < total; off += chPer, k++)
                    claim(p.StartUniverse + k, 1, Math.Min(chPer, total - off), "LED matrix");
            }
            foreach (var f in list)
            {
                if (f.T == null) continue;
                if (f.Address + f.T.Footprint - 1 > 512 && conflicts.Count < 6) conflicts.Add("#" + f.Id + " runs past channel 512");
                claim(f.Universe, f.Address, f.T.Footprint, "#" + f.Id);
            }
            string s = list.Count + " fixtures";
            var unis = list.Where(f => f.T != null).Select(f => f.Universe).Distinct().OrderBy(u => u).ToList();
            if (unis.Count > 0) s += " on universe" + (unis.Count > 1 ? "s " : " ") + string.Join(", ", unis);
            int missing = list.Count(f => f.T == null);
            if (missing > 0) s += "\n⚠ " + missing + " fixture(s) have a type that isn't in the library — Edit them to pick another type.";
            if (conflicts.Count > 0) s += "\n⚠ " + string.Join("\n⚠ ", conflicts);
            return s;
        }

        int NextFreeId() { lock (rig.Lock) return rig.Fixtures.Count == 0 ? 1 : rig.Fixtures.Max(f => f.Id) + 1; }

        void NextFreeAddress(int footprint, out int uni, out int addr)
        {
            var p = engine.Patch;
            int matrixLast = (p.MatrixEnabled && !p.MatrixDdp) ? p.StartUniverse + p.UniverseCount - 1 : 0;
            lock (rig.Lock)
            {
                var placed = rig.Fixtures.Where(f => f.T != null).ToList();
                if (placed.Count == 0) { uni = Math.Max(1, matrixLast + 1); addr = 1; return; }
                var last = placed.OrderBy(f => f.Universe).ThenBy(f => f.Address + f.T.Footprint).Last();
                uni = last.Universe; addr = last.Address + last.T.Footprint;
                if (uni <= matrixLast) { uni = matrixLast + 1; addr = 1; }
                if (addr + footprint - 1 > 512) { uni++; addr = 1; }
            }
        }

        async void AddFixtures()
        {
            var types = Library.All.OrderBy(t => t.Key).ToList();
            var d = new FormDialog("Add fixtures", "Add");
            var cbType = Ui.Combo(types.Select(t => t.Key + "  · " + t.Footprint + "ch"), 330);
            var nQty = Ui.Num(1, 512, 100, 1);
            var nId = Ui.Num(1, 99999, 100, NextFreeId());
            var tbName = Ui.Txt(200);
            var nU = Ui.Num(0, 63999, 100); var nAddr = Ui.Num(1, 512, 100, 1);
            var chkMap = Ui.Check("Pixel-map across the LED matrix (one row)");
            var nRow = Ui.Num(0, 511, 100);
            Action refresh = () =>
            {
                if (cbType.SelectedIndex < 0) return;
                var t = types[cbType.SelectedIndex];
                tbName.Text = t.Name;
                int u, a; NextFreeAddress(t.Footprint, out u, out a);
                nU.Value = u; nAddr.Value = a;
            };
            cbType.SelectionChanged += (s, e) => refresh();
            cbType.SelectedIndex = 0;
            refresh();
            d.AddRow("Type", cbType);
            d.AddRow("Quantity", nQty);
            d.AddRow("First ID", nId);
            d.AddRow("Name", tbName);
            d.AddRow("Universe", nU);
            d.AddRow("Address", nAddr);
            d.AddRow("", chkMap);
            d.AddRow("Matrix row (Y)", nRow);
            if (!await d.Run(this) || cbType.SelectedIndex < 0) return;

            var type = types[cbType.SelectedIndex];
            int qty = Ui.I(nQty.Value), id = Ui.I(nId.Value), uni = Ui.I(nU.Value), addr = Ui.I(nAddr.Value);
            var p = engine.Patch;
            var added = new List<int>();
            lock (rig.Lock)
            {
                var ids = new HashSet<int>(rig.Fixtures.Select(f => f.Id));
                for (int i = 0; i < qty; i++)
                {
                    while (ids.Contains(id)) id++;
                    if (addr + type.Footprint - 1 > 512) { uni++; addr = 1; }
                    var f = new Fixture { Id = id, Name = qty > 1 ? tbName.Text + " " + (i + 1) : tbName.Text, Type = type.Key, Universe = uni, Address = addr, T = type };
                    if (chkMap.IsChecked == true)
                    {
                        f.MapX = Math.Min(p.Width - 1, (int)((i + 0.5) * p.Width / qty));
                        f.MapY = Math.Min(p.Height - 1, Ui.I(nRow.Value));
                    }
                    rig.Fixtures.Add(f); added.Add(id); ids.Add(id);
                    id++; addr += type.Footprint;
                }
            }
            RefreshPatchList();
            SetSelection(added);
        }

        async void EditFixture()
        {
            var selIds = PatchSelectedIds();
            if (selIds.Count == 0) return;
            Fixture f;
            lock (rig.Lock) f = rig.ById(selIds[0]);
            if (f == null) return;
            var types = Library.All.OrderBy(t => t.Key).ToList();
            var d = new FormDialog("Edit fixture " + f.Id, "Save");
            var nId = Ui.Num(1, 99999, 100, f.Id);
            var tbName = Ui.Txt(220); tbName.Text = f.Name;
            var cbType = Ui.Combo(types.Select(t => t.Key), 330);
            int ti = types.FindIndex(t => t.Key == f.Type);
            if (ti < 0) { cbType.Items.Add("⚠ " + f.Type + " (missing)"); cbType.SelectedIndex = cbType.Items.Count - 1; }
            else cbType.SelectedIndex = ti;
            var nU = Ui.Num(0, 63999, 100, f.Universe);
            var nAddr = Ui.Num(1, 512, 100, f.Address);
            var nMx = Ui.Num(-1, 511, 90, f.MapX);
            var nMy = Ui.Num(-1, 511, 90, f.MapY);
            var chkIp = Ui.Check("Invert pan", f.InvertPan);
            var chkIt = Ui.Check("Invert tilt", f.InvertTilt);
            d.AddRow("ID", nId);
            d.AddRow("Name", tbName);
            d.AddRow("Type", cbType);
            d.AddRow("Universe", nU);
            d.AddRow("Address", nAddr);
            d.AddRow("Map X / Y", Ui.Row(nMx, nMy, Ui.Lbl("(-1 = not mapped)", Pal.B(Pal.Dim))));
            d.AddRow("", Ui.Row(chkIp, chkIt));
            if (!await d.Run(this)) return;
            int newId = Ui.I(nId.Value);
            bool taken;
            lock (rig.Lock) taken = newId != f.Id && rig.Fixtures.Any(x => x.Id == newId);
            if (taken) { await Dialogs.Message(this, "ID " + newId + " is already used."); return; }
            lock (rig.Lock)
            {
                f.Id = newId; f.Name = tbName.Text ?? "";
                if (cbType.SelectedIndex >= 0 && cbType.SelectedIndex < types.Count) f.Type = types[cbType.SelectedIndex].Key;
                f.Universe = Ui.I(nU.Value); f.Address = Ui.I(nAddr.Value);
                f.MapX = Ui.I(nMx.Value); f.MapY = Ui.I(nMy.Value);
                f.InvertPan = chkIp.IsChecked == true; f.InvertTilt = chkIt.IsChecked == true;
            }
            RefreshPatchList();
        }

        async void DeleteFixtures()
        {
            var ids = PatchSelectedIds();
            if (ids.Count == 0) return;
            if (!await Dialogs.Confirm(this, "Delete " + ids.Count + " fixture(s) from the patch?", "Delete", "Delete")) return;
            lock (rig.Lock)
            {
                rig.Fixtures.RemoveAll(f => ids.Contains(f.Id));
                foreach (int id in ids) rig.Prog.Remove(id);
            }
            RefreshPatchList();
            SetSelection(new List<int>());
        }

        void AddDemoRig()
        {
            var items = new[] {
                new { T = "Generic / RGBW Par (7ch)", N = "Par", Q = 8 },
                new { T = "Generic / Moving Head Spot (13ch)", N = "Spot", Q = 4 },
                new { T = "Generic / Moving Head Wash (14ch)", N = "Wash", Q = 4 },
                new { T = "Generic / Strobe (2ch)", N = "Strobe", Q = 2 },
            };
            int id = NextFreeId();
            var added = new List<int>();
            foreach (var it in items)
            {
                var t = Library.Find(it.T);
                if (t == null) continue;
                int uni, addr;
                NextFreeAddress(t.Footprint, out uni, out addr);
                lock (rig.Lock)
                    for (int i = 0; i < it.Q; i++)
                    {
                        if (addr + t.Footprint - 1 > 512) { uni++; addr = 1; }
                        rig.Fixtures.Add(new Fixture { Id = id, Name = it.N + " " + (i + 1), Type = t.Key, Universe = uni, Address = addr, T = t });
                        added.Add(id);
                        id++; addr += t.Footprint;
                    }
            }
            groups.Add(new Group { Name = "Pars", Ids = added.Take(8).ToList() });
            groups.Add(new Group { Name = "Spots", Ids = added.Skip(8).Take(4).ToList() });
            groups.Add(new Group { Name = "Washes", Ids = added.Skip(12).Take(4).ToList() });
            RebuildGroups();
            RefreshPatchList();
        }

        // ============================================================ setup
        Control BuildSetupPage()
        {
            var page = new StackPanel { Width = PageW, HorizontalAlignment = HorizontalAlignment.Left };
            page.Children.Add(Ui.Header("DMX output (fixtures + matrix)"));
            var g2 = Ui.Form();
            cbProto = Ui.Combo(new[] { "Art-Net", "sACN (E1.31)" });
            cbProto.SelectionChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g2, "Protocol", cbProto);
            tbIP = Ui.Txt(200); tbIP.TextChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g2, "Target IP", tbIP);
            Ui.AddRow(g2, "", Ui.Hint("255.255.255.255 = broadcast to the whole network. For sACN leave blank to use multicast.", 340));
            tbUniIPs = Ui.Txt(300);
            Ui.AddRow(g2, "Per-universe IPs", tbUniIPs);
            Ui.AddRow(g2, "", Ui.Hint("Optional, e.g.  3=192.168.1.51; 4=192.168.1.51  (when universes go to different nodes)", 340));
            nFps = Ui.Num(5, 120, 100);
            Ui.AddRow(g2, "Frame rate", Ui.Row(nFps, Ui.Lbl("fps")));
            page.Children.Add(g2);

            page.Children.Add(Ui.Header("LED matrix"));
            var g = Ui.Form();
            chkMatrixOn = Ui.Check("Send the LED matrix"); chkMatrixOn.IsCheckedChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g, "", chkMatrixOn);
            nWidth = Ui.Num(1, 512, 100); nHeight = Ui.Num(1, 512, 100);
            nWidth.ValueChanged += (s, e) => UpdatePatchInfo(); nHeight.ValueChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g, "Size (W × H)", Ui.Row(nWidth, Ui.Lbl("×"), nHeight, Ui.Lbl("pixels")));
            nPX = Ui.Num(1, 64, 90); nPY = Ui.Num(1, 64, 90);
            nPX.ValueChanged += (s, e) => UpdatePatchInfo(); nPY.ValueChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g, "Panels (X × Y)", Ui.Row(nPX, Ui.Lbl("×"), nPY));
            Ui.AddRow(g, "", Ui.Hint("Panels chain left → right, top → bottom.", 340));
            cbWiring = Ui.Combo(new[] { "Horizontal (rows)", "Vertical (columns)" });
            Ui.AddRow(g, "Strip runs", cbWiring);
            cbCorner = Ui.Combo(new[] { "Top left", "Top right", "Bottom left", "Bottom right" });
            Ui.AddRow(g, "First pixel", cbCorner);
            chkSerp = Ui.Check("Serpentine / zig-zag");
            Ui.AddRow(g, "", chkSerp);
            cbOrder = Ui.Combo(Enum.GetNames(typeof(ColorOrder)));
            Ui.AddRow(g, "Color order", cbOrder);
            nUni = Ui.Num(0, 63999, 100); nUni.ValueChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g, "Start universe", nUni);
            nPPU = Ui.Num(1, 170, 100); nPPU.ValueChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g, "Pixels / universe", nPPU);
            nGamma = Ui.Num(1, 3.5m, 100, 2.2m, 1);
            Ui.AddRow(g, "Gamma", nGamma);
            chkDdp = Ui.Check("Send matrix by DDP instead (WLED)"); chkDdp.IsCheckedChanged += (s, e) => UpdatePatchInfo();
            tbDdpIP = Ui.Txt(140); tbDdpIP.TextChanged += (s, e) => UpdatePatchInfo();
            Ui.AddRow(g, "", chkDdp);
            Ui.AddRow(g, "DDP IP", tbDdpIP);
            page.Children.Add(g);

            var apply = Ui.Btn("Apply setup", () => ApplyPatch());
            apply.Background = Pal.B(Pal.Accent); apply.FontWeight = FontWeight.Bold;
            page.Children.Add(apply);
            lblPatchInfo = new TextBlock { Foreground = Pal.B(Pal.Dim), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6) };
            page.Children.Add(lblPatchInfo);

            page.Children.Add(Ui.Header("Test"));
            cbTest = Ui.Combo(new[] { "Off", "Wiring walk (red = pixel 1, green = universe start)", "Universe colors", "Panel colors", "R → G → B cycle", "All white" }, 380);
            cbTest.SelectionChanged += (s, e) => { if (cbTest.SelectedIndex >= 0) engine.Test = (TestPattern)cbTest.SelectedIndex; };
            page.Children.Add(cbTest);

            page.Children.Add(Ui.Header("Video (FFmpeg)"));
            tbFfmpeg = Ui.Txt(300);
            tbFfmpeg.TextChanged += (s, e) => { ffmpegPath = (tbFfmpeg.Text ?? "").Trim(); engine.FfmpegPath = ffmpegPath; UpdateFfmpegLabel(); };
            page.Children.Add(Ui.Row(tbFfmpeg, Ui.Btn("Browse…", async () =>
            {
                string p = await Dialogs.OpenFile(this, "Find FFmpeg", "FFmpeg", Os.IsWindows ? "ffmpeg.exe" : "ffmpeg");
                if (p != null) tbFfmpeg.Text = p;
            })));
            lblFfmpeg = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
            page.Children.Add(lblFfmpeg);
            page.Children.Add(Ui.Hint("Show files and settings are kept in " + AppPaths.DataDir, PageW));
            return page;
        }

        void LoadPatchUi(PatchSettings p)
        {
            loading = true;
            nWidth.Value = p.Width; nHeight.Value = p.Height;
            nPX.Value = p.PanelsX; nPY.Value = p.PanelsY;
            cbWiring.SelectedIndex = (int)p.Wiring;
            cbCorner.SelectedIndex = (int)p.StartCorner;
            chkSerp.IsChecked = p.Serpentine;
            cbOrder.SelectedIndex = (int)p.Order;
            cbProto.SelectedIndex = p.Protocol == Protocol.sACN ? 1 : 0;
            chkMatrixOn.IsChecked = p.MatrixEnabled;
            chkDdp.IsChecked = p.MatrixDdp;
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
            return new PatchSettings
            {
                Width = Math.Max(1, Ui.I(nWidth.Value)), Height = Math.Max(1, Ui.I(nHeight.Value)),
                PanelsX = Math.Max(1, Ui.I(nPX.Value)), PanelsY = Math.Max(1, Ui.I(nPY.Value)),
                Wiring = (Wiring)Math.Max(0, cbWiring.SelectedIndex),
                StartCorner = (Corner)Math.Max(0, cbCorner.SelectedIndex),
                Serpentine = chkSerp.IsChecked == true,
                Order = (ColorOrder)Math.Max(0, cbOrder.SelectedIndex),
                Protocol = cbProto.SelectedIndex == 1 ? Protocol.sACN : Protocol.ArtNet,
                MatrixEnabled = chkMatrixOn.IsChecked == true,
                MatrixDdp = chkDdp.IsChecked == true,
                DdpIP = (tbDdpIP.Text ?? "").Trim(),
                TargetIP = (tbIP.Text ?? "").Trim(),
                StartUniverse = Ui.I(nUni.Value),
                PixelsPerUniverse = Math.Max(1, Ui.I(nPPU.Value)),
                UniverseIPs = tbUniIPs.Text ?? "",
                Gamma = Ui.D(nGamma.Value) <= 0 ? 2.2 : Ui.D(nGamma.Value),
                Fps = Math.Max(5, Ui.I(nFps.Value)),
            };
        }

        void UpdatePatchInfo()
        {
            if (loading || lblPatchInfo == null || tbDdpIP == null || nPPU == null || chkDdp == null) return;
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
                txt += u + " universe" + (u == 1 ? "" : "s") + ":  " + first + (u > 1 ? " – " + (first + u - 1) : "") + "  (" + p.PixelsPerUniverse + " px each)\n";
                if (u > PatchSettings.MaxUniverses) txt += "⚠ Too many universes (max " + PatchSettings.MaxUniverses + ")";
                else if (p.Protocol == Protocol.ArtNet) txt += "Art-Net → " + (p.TargetIP == "" ? "(set an IP)" : p.TargetIP) + ":6454";
                else txt += "sACN → " + (p.TargetIP == "" ? "multicast 239.255.x.x" : p.TargetIP) + ":5568";
            }
            lblPatchInfo.Text = txt;
        }

        async void ApplyPatch()
        {
            var p = ReadPatchUi();
            if (p.Width % p.PanelsX != 0 || p.Height % p.PanelsY != 0)
            { await Dialogs.Message(this, "Width and height must divide evenly by the number of panels."); return; }
            if (p.MatrixEnabled && !p.MatrixDdp && p.UniverseCount > PatchSettings.MaxUniverses)
            { await Dialogs.Message(this, "That needs " + p.UniverseCount + " universes; the limit is " + PatchSettings.MaxUniverses + "."); return; }
            if (p.Protocol == Protocol.sACN && p.StartUniverse < 1) { p.StartUniverse = 1; nUni.Value = 1; }
            engine.SetPatch(p);
            UpdatePatchInfo();
        }

        void UpdateFfmpegLabel()
        {
            if (lblFfmpeg == null) return;
            string f = FfmpegSource.Find(ffmpegPath);
            if (f != null) { lblFfmpeg.Text = "✔ Using " + f; lblFfmpeg.Foreground = Pal.B(90, 200, 120); }
            else { lblFfmpeg.Text = FfmpegMissingText(); lblFfmpeg.Foreground = Pal.B(Pal.Warn); }
        }

        static string FfmpegMissingText()
        {
            if (Os.IsMac)
                return "FFmpeg not found. Video files, cameras and screen capture need it (effects, images and text don't). " +
                       "Install it with Homebrew:  brew install ffmpeg   then restart Beamline, or browse to the ffmpeg program above.";
            if (!Os.IsWindows)
                return "FFmpeg not found. Video files and cameras need it. Install it with your package manager (e.g. apt install ffmpeg).";
            return "FFmpeg not found. Video files and cameras need it (effects, images, text and screen capture don't). " +
                   "Install it with:  winget install Gyan.FFmpeg   then restart Beamline, or browse to ffmpeg.exe above.";
        }
    }
}
