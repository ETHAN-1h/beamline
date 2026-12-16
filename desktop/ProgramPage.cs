using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Beamline
{
    // Program tab: parameter area (colour wheel / sliders / position pad / FX), family icons,
    // selection tools, group grid and presets. Same behaviour as ProgramUI.cs in the Windows build.
    partial class MainWindow
    {
        StackPanel famPanel;
        WrapPanel presetPanel;
        GroupGrid groupGrid;
        IconBar famBar, toolBar;
        TextBlock lblSel, lblProg, lblPresetHeader;
        int family = 1;               // 0 Intensity, 1 Color, 2 Position, 3 Beam, 4 FX
        bool paramLoading;
        int posFan = 0;
        Control fxBox;
        ComboBox cbFxType;
        Slider tbFxSpeed, tbFxSize, tbFxSpread;
        TextBlock lblFxSpeed, lblFxSize, lblFxSpread;
        ListBox lbFx;

        static readonly string[] FamNames = { "Intensity", "Color", "Position", "Beam", "FX" };
        const double PageW = 492;

        Control BuildProgramPage()
        {
            var page = new StackPanel { Width = PageW, HorizontalAlignment = HorizontalAlignment.Left };

            famPanel = new StackPanel { MinHeight = 120, Margin = new Thickness(0, 4, 0, 0) };
            page.Children.Add(famPanel);

            famBar = new IconBar { ShowLabels = false, ItemWidth = 50, Height = 50, Background = Pal.B(20, 20, 22), Margin = new Thickness(0, 6, 0, 0) };
            var famIcons = new IconDraw[] { IconBar.Sliders, IconBar.Swatch, IconBar.Crosshair, IconBar.Beam, IconBar.FxIcon };
            for (int i = 0; i < FamNames.Length; i++)
            {
                int idx = i;
                famBar.Add(FamNames[i], famIcons[i], () => { family = idx; RebuildFamily(); }, () => family == idx);
            }
            page.Children.Add(famBar);

            toolBar = new IconBar { Height = 62, Margin = new Thickness(0, 4, 0, 0) };
            toolBar.Add("Last", IconBar.ArrowLeft, () => StepSelection(-1));
            toolBar.Add("Next", IconBar.ArrowRight, () => StepSelection(1));
            toolBar.Add("HighLight", IconBar.Bulb, () => { rig.Highlight = !rig.Highlight; }, () => rig.Highlight);
            toolBar.Add("Locate", IconBar.Crosshair, () => Locate());
            toolBar.Add("Odd", IconBar.GridOdd, () => OddEven(0));
            toolBar.Add("Even", IconBar.GridEven, () => OddEven(1));
            toolBar.Add("Deselect", IconBar.GridEmpty, () => SetSelection(new List<int>()));
            toolBar.Add("Select All", IconBar.GridFull, () => SetSelection(AllIds()));
            toolBar.Add("Clear", IconBar.Eraser, () => { rig.ClearProgrammer(); RefreshFxList(); RebuildFamily(); });
            page.Children.Add(toolBar);

            lblSel = Ui.Hint("", PageW);
            page.Children.Add(lblSel);

            groupGrid = new GroupGrid { Margin = new Thickness(0, 2, 0, 0) };
            groupGrid.Selection = () => rig.Selection;
            groupGrid.GroupClicked = (g, add) =>
            {
                var s = add ? new List<int>(rig.Selection) : new List<int>();
                foreach (int id in g.Ids) if (!s.Contains(id)) s.Add(id);
                SetSelection(s);
            };
            groupGrid.EmptyClicked = async slot =>
            {
                if (rig.Selection.Count == 0) return;
                string n = await Dialogs.Prompt(this, "Record group " + slot, "Group name:", "Group " + slot);
                if (n == null) return;
                groups.Add(new Group { Name = n, Number = slot, Ids = new List<int>(rig.Selection) });
                RebuildGroups();
            };
            groupGrid.GroupMenu = g => GroupMenu(g);
            page.Children.Add(groupGrid);
            page.Children.Add(Ui.Hint("Tap a group to select it (" + AddKey + " = add). Select fixtures, then tap an empty box to record a group. Right-click a group to edit it.", PageW));

            lblPresetHeader = Ui.Header("Presets");
            page.Children.Add(lblPresetHeader);
            presetPanel = new WrapPanel { Margin = new Thickness(0, 2) };
            page.Children.Add(presetPanel);

            lblProg = Ui.Hint("", PageW);
            page.Children.Add(lblProg);
            fxBox = BuildFxBox();
            return page;
        }

        static string AddKey { get { return Os.IsMac ? "⌘" : "Ctrl"; } }

        List<int> AllIds() { lock (rig.Lock) return rig.Fixtures.OrderBy(f => f.Id).Select(f => f.Id).ToList(); }

        void SetSelection(List<int> ids)
        {
            rig.Selection = ids;
            lblSel.Text = ids.Count == 0 ? "Nothing selected — click fixture tiles (" + AddKey + " = add, Shift = range, drag = box) or a group."
                                         : ids.Count + " selected: " + Compact(ids);
            fixView.InvalidateVisual();
            groupGrid?.InvalidateVisual();
            RebuildFamily();
        }

        static string Compact(List<int> ids)
        {
            var parts = new List<string>();
            int i = 0;
            while (i < ids.Count)
            {
                int j = i;
                while (j + 1 < ids.Count && ids[j + 1] == ids[j] + 1) j++;
                parts.Add(j > i + 1 ? ids[i] + "–" + ids[j] : (j == i + 1 ? ids[i] + ", " + ids[j] : ids[i].ToString()));
                i = j + 1;
            }
            string s = string.Join(", ", parts);
            return s.Length > 120 ? s.Substring(0, 120) + "…" : s;
        }

        void StepSelection(int dir)
        {
            var all = AllIds();
            if (all.Count == 0) return;
            var s = rig.Selection;
            int cur = s.Count > 0 ? all.IndexOf(s[s.Count - 1]) : (dir > 0 ? -1 : 0);
            int n = ((cur + dir) % all.Count + all.Count) % all.Count;
            SetSelection(new List<int> { all[n] });
        }

        void OddEven(int which)
        {
            var src = rig.Selection.Count > 1 ? rig.Selection : AllIds();
            var l = new List<int>();
            for (int i = which; i < src.Count; i += 2) l.Add(src[i]);
            SetSelection(l);
        }

        List<Fixture> SelectedFixtures()
        {
            var l = new List<Fixture>();
            lock (rig.Lock)
                foreach (int id in rig.Selection)
                {
                    var f = rig.ById(id);
                    if (f != null && f.T != null) l.Add(f);
                }
            return l;
        }

        static bool InFamily(string attr, int fam)
        {
            var f = Attrs.FamilyOf(attr);
            if (fam == 3) return f == Family.Beam || f == Family.Control;
            return (int)f == fam;
        }

        void RebuildFamily()
        {
            if (famPanel == null) return;
            famBar.InvalidateVisual(); toolBar.InvalidateVisual();
            famPanel.Children.Clear();
            var fixtures = SelectedFixtures();
            if (family == 4) { famPanel.Children.Add(fxBox); RefreshFxList(); }
            else if (fixtures.Count == 0)
            {
                if (family == 1) AddColorPicker(new List<int>());
                else famPanel.Children.Add(Ui.Hint("No fixture selected — pick fixtures on the left or tap a group below.", PageW));
            }
            else
            {
                var ids = fixtures.Select(f => f.Id).ToList();
                if (family == 0)
                {
                    var row = Ui.Row();
                    foreach (var lv in new[] { new { N = "Full", V = 1.0 }, new { N = "75%", V = 0.75 }, new { N = "50%", V = 0.5 }, new { N = "25%", V = 0.25 }, new { N = "Out", V = 0.0 } })
                    {
                        var x = lv;
                        row.Children.Add(Ui.Btn(x.N, () => { rig.Set(ids, "Dimmer", x.V); RebuildFamily(); }));
                    }
                    famPanel.Children.Add(row);
                }
                if (family == 1) AddColorPicker(ids);
                if (family == 2) AddPositionPad(fixtures);
                var attrs = Attrs.All.Where(a => InFamily(a, family) && fixtures.Any(f => f.T.Attributes().Contains(a))).ToList();
                if (attrs.Count == 0) famPanel.Children.Add(Ui.Hint("The selected fixtures have no " + FamNames[family].ToLower() + " parameters.", PageW));
                foreach (var a in attrs) AddParamRow(a, fixtures, ids);
            }
            RebuildPresets();
        }

        static string Fmt(double v) { return Math.Round(v * 100) + "%  (" + (int)Math.Round(v * 255) + ")"; }

        void AddParamRow(string attr, List<Fixture> fixtures, List<int> ids)
        {
            var first = fixtures.First(f => f.T.Attributes().Contains(attr));
            double v = rig.Current(first.Id, attr);
            bool inProg = fixtures.Any(f => rig.InProg(f.Id, attr));
            var name = Ui.Lbl(Attrs.Label(attr), Pal.B(inProg ? Pal.ProgRed : Pal.Text)); name.Width = 110;
            var tb = Ui.Slider(0, 1000, 210); tb.Value = Math.Round(Math.Max(0, Math.Min(1, v)) * 1000);
            tb.SmallChange = 10; tb.LargeChange = 100;
            var val = Ui.Lbl(Fmt(v)); val.Width = 86;
            ComboBox cb = null;
            ChannelDef cd = first.T.Get(attr);
            tb.PropertyChanged += (s, e) =>
            {
                if (e.Property != Slider.ValueProperty || paramLoading) return;
                double nv = tb.Value / 1000.0;
                rig.Set(ids, attr, nv);
                val.Text = Fmt(nv); name.Foreground = Pal.B(Pal.ProgRed);
                if (cb != null) { paramLoading = true; cb.SelectedIndex = RangeIndex(cd, nv); paramLoading = false; }
            };
            var rel = Ui.Btn("✕", () => { rig.Release(ids, attr); RebuildFamily(); });
            rel.Padding = new Thickness(6, 2);
            famPanel.Children.Add(Ui.Row(name, tb, val, rel));
            if (cd != null && cd.Ranges.Count > 0)
            {
                cb = Ui.Combo(cd.Ranges.Select(r => r.Name + "   (" + r.From + "–" + r.To + ")"), 250);
                cb.SelectedIndex = RangeIndex(cd, v);
                cb.SelectionChanged += (s, e) =>
                {
                    if (paramLoading || cb.SelectedIndex < 0) return;
                    double nv = cd.Ranges[cb.SelectedIndex].Mid;
                    rig.Set(ids, attr, nv);
                    paramLoading = true; tb.Value = Math.Round(nv * 1000); paramLoading = false;
                    val.Text = Fmt(nv); name.Foreground = Pal.B(Pal.ProgRed);
                };
                famPanel.Children.Add(Ui.Row(new Border { Width = 116 }, cb));
            }
        }

        static int RangeIndex(ChannelDef cd, double v)
        {
            int dmx = (int)Math.Round(v * 255);
            for (int i = 0; i < cd.Ranges.Count; i++) if (dmx >= cd.Ranges[i].From && dmx <= cd.Ranges[i].To) return i;
            return -1;
        }

        void AddColorPicker(List<int> ids)
        {
            var wheel = new ColorWheel { Width = PageW, Height = 330 };
            var fx0 = ids.Count > 0 ? rig.ById(ids[0]) : null;
            if (fx0 != null && fx0.T != null && fx0.T.HasRgb) wheel.SetRgb(rig.Current(fx0.Id, "Red"), rig.Current(fx0.Id, "Green"), rig.Current(fx0.Id, "Blue"));
            else wheel.SetRgb(1, 1, 1);
            wheel.Changed = (r, g, b) => { if (ids.Count > 0) rig.SetColor(ids, r, g, b); };
            wheel.Released = () => { if (ids.Count > 0) RebuildFamily(); };
            famPanel.Children.Add(wheel);
            if (ids.Count == 0) return;
            var swatches = new[] {
                new { N = "Red", C = Color.FromRgb(255, 0, 0) }, new { N = "Orange", C = Color.FromRgb(255, 128, 0) },
                new { N = "Yellow", C = Color.FromRgb(255, 255, 0) }, new { N = "Green", C = Color.FromRgb(0, 255, 0) },
                new { N = "Cyan", C = Color.FromRgb(0, 255, 255) }, new { N = "Blue", C = Color.FromRgb(0, 0, 255) },
                new { N = "Purple", C = Color.FromRgb(128, 0, 255) }, new { N = "Magenta", C = Color.FromRgb(255, 0, 255) },
                new { N = "Pink", C = Color.FromRgb(255, 100, 180) }, new { N = "Warm", C = Color.FromRgb(255, 190, 110) },
                new { N = "White", C = Color.FromRgb(255, 255, 255) },
            };
            var f = new WrapPanel { Margin = new Thickness(0, 2) };
            foreach (var sw in swatches)
            {
                var c = sw.C;
                var b = Ui.Btn("", () => { rig.SetColor(ids, c.R / 255.0, c.G / 255.0, c.B / 255.0); RebuildFamily(); });
                b.Width = 36; b.Height = 26; b.Background = new SolidColorBrush(c);
                ToolTip.SetTip(b, sw.N);
                f.Children.Add(b);
            }
            f.Children.Add(Ui.Btn("Pick…", async () =>
            {
                var c = await Dialogs.PickColor(this, Colors.White);
                if (c == null) return;
                rig.SetColor(ids, c.Value.R / 255.0, c.Value.G / 255.0, c.Value.B / 255.0);
                RebuildFamily();
            }));
            famPanel.Children.Add(f);
        }

        void AddPositionPad(List<Fixture> fixtures)
        {
            var movers = fixtures.Where(x => x.T.Has("Pan") || x.T.Has("Tilt")).ToList();
            if (movers.Count == 0) return;
            var pad = new XYPad { Width = 220, Height = 220, Margin = new Thickness(0, 0, 10, 0) };
            pad.X = rig.Current(movers[0].Id, "Pan"); pad.Y = rig.Current(movers[0].Id, "Tilt");
            var ids = movers.Select(m => m.Id).ToList();
            pad.Moved += (x, y) => ApplyPosition(ids, x, y);
            pad.Released += () => RebuildFamily();
            var fan = Ui.Slider(-100, 100, 160); fan.Value = posFan;
            var fanLbl = Ui.Lbl("Fan " + posFan);
            fan.PropertyChanged += (s, e) =>
            {
                if (e.Property != Slider.ValueProperty) return;
                posFan = (int)Math.Round(fan.Value); fanLbl.Text = "Fan " + posFan; ApplyPosition(ids, pad.X, pad.Y);
            };
            var side = Ui.Col(
                Ui.Btn("Center", () => { pad.X = 0.5; pad.Y = 0.5; pad.InvalidateVisual(); ApplyPosition(ids, 0.5, 0.5); RebuildFamily(); }),
                fanLbl, fan,
                Ui.Hint("Drag in the pad: left/right = pan, up/down = tilt. Fan spreads pan across the selection.", 200));
            famPanel.Children.Add(Ui.Row(pad, side));
        }

        void ApplyPosition(List<int> ids, double x, double y)
        {
            int n = ids.Count;
            lock (rig.Lock)
                for (int i = 0; i < n; i++)
                {
                    double off = n > 1 ? (posFan / 100.0) * 0.5 * (i / (n - 1.0) - 0.5) : 0;
                    rig.SetOne(ids[i], "Pan", x + off);
                    rig.SetOne(ids[i], "Tilt", y);
                }
        }

        void Locate()
        {
            var fixtures = SelectedFixtures();
            if (fixtures.Count == 0) return;
            var ids = fixtures.Select(f => f.Id).ToList();
            lock (rig.Lock)
                foreach (var f in fixtures)
                {
                    rig.SetOne(f.Id, "Dimmer", 1);
                    rig.SetOne(f.Id, "Pan", 0.5); rig.SetOne(f.Id, "Tilt", 0.5);
                    foreach (var c in f.T.Channels)
                        if (c.Attr == "Shutter" || c.Attr == "ColorWheel" || c.Attr == "Gobo" || c.Attr == "Prism" || c.Attr == "GoboRotate" ||
                            c.Attr == "Zoom" || c.Attr == "Focus" || c.Attr == "Iris" || c.Attr == "Frost")
                            rig.SetOne(f.Id, c.Attr, (c.Highlight >= 0 ? c.Highlight : c.Default) / 255.0);
                }
            rig.SetColor(ids, 1, 1, 1);
            RebuildFamily();
        }

        // ---- FX
        Control BuildFxBox()
        {
            var g = Ui.Form();
            cbFxType = Ui.Combo(FxDef.Types); cbFxType.SelectedIndex = 0;
            Ui.AddRow(g, "Effect", cbFxType);
            tbFxSpeed = Ui.Slider(5, 400); tbFxSpeed.Value = 50; lblFxSpeed = Ui.Lbl("");
            Ui.AddRow(g, "Speed", Ui.Row(tbFxSpeed, lblFxSpeed));
            tbFxSize = Ui.Slider(0, 100); tbFxSize.Value = 100; lblFxSize = Ui.Lbl("");
            Ui.AddRow(g, "Size", Ui.Row(tbFxSize, lblFxSize));
            tbFxSpread = Ui.Slider(0, 100); tbFxSpread.Value = 100; lblFxSpread = Ui.Lbl("");
            Ui.AddRow(g, "Spread", Ui.Row(tbFxSpread, lblFxSpread));
            Action upd = () =>
            {
                lblFxSpeed.Text = (Math.Round(tbFxSpeed.Value) / 100.0).ToString("0.00") + " Hz";
                lblFxSize.Text = Math.Round(tbFxSize.Value) + "%";
                lblFxSpread.Text = Math.Round(tbFxSpread.Value) + "%";
            };
            foreach (var t in new[] { tbFxSpeed, tbFxSize, tbFxSpread })
                t.PropertyChanged += (s, e) => { if (e.Property == Slider.ValueProperty) upd(); };
            upd();
            lbFx = new ListBox { Width = 470, Height = 110, Background = Pal.B(Pal.Input), HorizontalAlignment = HorizontalAlignment.Left };
            return Ui.Col(g,
                Ui.Btn("Apply to selection", () => ApplyFx()),
                Ui.Lbl("Running in programmer:"),
                lbFx,
                Ui.Row(Ui.Btn("Remove", () =>
                {
                    int i = lbFx.SelectedIndex;
                    if (i < 0) return;
                    lock (rig.Lock) if (i < rig.ProgFx.Count) rig.ProgFx.RemoveAt(i);
                    RefreshFxList();
                }), Ui.Btn("Clear all FX", () => { lock (rig.Lock) rig.ProgFx.Clear(); RefreshFxList(); })),
                Ui.Hint("Spread offsets each fixture in selection order: 100% = one full wave across the selection (a chase), 0% = all in sync.", PageW));
        }

        async void ApplyFx()
        {
            var s = rig.Selection;
            if (s.Count == 0) { await Dialogs.Message(this, "Select fixtures first."); return; }
            var fx = new FxDef
            {
                Type = (string)cbFxType.SelectedItem,
                Speed = Math.Round(tbFxSpeed.Value) / 100.0, Size = Math.Round(tbFxSize.Value) / 100.0, Spread = Math.Round(tbFxSpread.Value) / 100.0,
                Ids = new List<int>(s),
            };
            lock (rig.Lock)
            {
                rig.ProgFx.RemoveAll(o => o.Type == fx.Type && o.Ids.SequenceEqual(fx.Ids));
                rig.ProgFx.Add(fx);
            }
            RefreshFxList();
        }

        void RefreshFxList()
        {
            if (lbFx == null) return;
            lbFx.Items.Clear();
            lock (rig.Lock) foreach (var f in rig.ProgFx) lbFx.Items.Add(f.ToString());
        }

        // ---- groups & presets
        void RebuildGroups()
        {
            groupGrid.Groups = groups;
            groupGrid.Number();
        }

        void GroupMenu(Group g)
        {
            var items = new List<MenuItem>();
            Action<string, Action> add = (t, a) => { var m = new MenuItem { Header = t }; m.Click += (s, e) => a(); items.Add(m); };
            add("Overwrite with selection", () => { if (rig.Selection.Count > 0) { g.Ids = new List<int>(rig.Selection); groupGrid.InvalidateVisual(); } });
            add("Rename…", async () => { string n = await Dialogs.Prompt(this, "Rename group", "Name:", g.Name); if (n != null) { g.Name = n; RebuildGroups(); } });
            add("Colour…", async () =>
            {
                var c = await Dialogs.PickColor(this, g.Color != 0 ? Pal.FromArgb(g.Color) : Colors.White, "Group colour");
                if (c != null) { g.Color = Pal.ToArgb(c.Value); RebuildGroups(); }
            });
            add("No colour", () => { g.Color = 0; RebuildGroups(); });
            add("Delete", () => { groups.Remove(g); RebuildGroups(); });
            new ContextMenu { ItemsSource = items }.Open(groupGrid);
        }

        void RebuildPresets()
        {
            if (presetPanel == null) return;
            presetPanel.Children.Clear();
            bool show = family < 4;
            lblPresetHeader.IsVisible = presetPanel.IsVisible = show;
            if (!show) return;
            var fam = (Family)family;
            lblPresetHeader.Text = FamNames[family] + " presets";
            foreach (var p in presets.Where(x => x.Family == fam))
            {
                var pr = p;
                var b = Ui.Btn(p.Name, () => { var s = rig.Selection; rig.Load(pr.Values, s.Count > 0 ? s : null); RebuildFamily(); });
                b.Background = Pal.B(40, 70, 70);
                b.ContextRequested += (s, e) => { PresetMenu(pr, b); e.Handled = true; };
                presetPanel.Children.Add(b);
            }
            presetPanel.Children.Add(Ui.Btn("+ Record preset", () => RecordPreset(null)));
        }

        async void RecordPreset(Preset existing)
        {
            var s = new HashSet<int>(rig.Selection);
            int fam = family;
            var vals = rig.Snapshot((id, a) => s.Contains(id) && InFamily(a, fam));
            if (vals.Count == 0)
            {
                await Dialogs.Message(this, "Select fixtures and set some " + FamNames[fam].ToLower() + " values first — those get stored in the preset.");
                return;
            }
            if (existing != null) { existing.Values = vals; return; }
            string n = await Dialogs.Prompt(this, "New preset", "Preset name:", FamNames[fam] + " " + (presets.Count(p => (int)p.Family == fam) + 1));
            if (n == null) return;
            presets.Add(new Preset { Name = n, Family = (Family)fam, Values = vals });
            RebuildPresets();
        }

        void PresetMenu(Preset p, Control c)
        {
            var items = new List<MenuItem>();
            Action<string, Action> add = (t, a) => { var m = new MenuItem { Header = t }; m.Click += (s, e) => a(); items.Add(m); };
            add("Overwrite with programmer", () => RecordPreset(p));
            add("Rename…", async () => { string n = await Dialogs.Prompt(this, "Rename preset", "Name:", p.Name); if (n != null) { p.Name = n; RebuildPresets(); } });
            add("Delete", () => { presets.Remove(p); RebuildPresets(); });
            new ContextMenu { ItemsSource = items }.Open(c);
        }
    }
}
