using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Beamline
{
    public partial class MainForm
    {
        Rig rig;
        List<Group> groups = new List<Group>();
        List<Preset> presets = new List<Preset>();
        FixtureView fixView;

        // program page
        FlowLayoutPanel famPanel, presetPanel;
        GroupGrid groupGrid;
        IconBar famBar;
        Label lblSel, lblProg, lblPresetHeader;
        int family = 1;               // 0 Intensity, 1 Color, 2 Position, 3 Beam, 4 FX
        bool paramLoading;
        int posFan = 0;
        Control fxBox;
        ComboBox cbFxType;
        TrackBar tbFxSpeed, tbFxSize, tbFxSpread;
        Label lblFxSpeed, lblFxSize, lblFxSpread;
        ListBox lbFx;

        // patch page
        ListView lvFix;
        Label lblPatchSummary;

        static readonly string[] FamNames = { "Intensity", "Color", "Position", "Beam", "FX" };

        // ============================================================ Program page
        Control BuildProgramPage()
        {
            var page = Page();
            int W = S(492);

            // parameter area on top (colour wheel, sliders, position pad…) like a console's encoder area
            famPanel = new FlowLayoutPanel();
            famPanel.FlowDirection = FlowDirection.TopDown; famPanel.WrapContents = false; famPanel.AutoSize = true;
            famPanel.MinimumSize = new Size(W, S(120));
            famPanel.Margin = new Padding(0, S(4), 0, 0);
            page.Controls.Add(famPanel);

            // family icons (Intensity, Colour, Position, Beam, FX)
            famBar = new IconBar(); famBar.ShowLabels = false; famBar.ItemWidth = S(50);
            famBar.Size = new Size(W, S(50)); famBar.BackColor = Color.FromArgb(20, 20, 22);
            famBar.Margin = new Padding(0, S(6), 0, 0);
            var famIcons = new Action<Graphics, Rectangle, Pen, Brush>[] { IconBar.Sliders, IconBar.Swatch, IconBar.Crosshair, IconBar.Beam, IconBar.FxIcon };
            for (int i = 0; i < FamNames.Length; i++)
            {
                int idx = i;
                famBar.Add(FamNames[i], famIcons[i], () => { family = idx; RebuildFamily(); }, () => family == idx);
            }
            page.Controls.Add(famBar);

            // selection tools
            var tools = new IconBar(); tools.Size = new Size(W, S(62)); tools.Margin = new Padding(0, S(4), 0, 0);
            tools.Add("Last", IconBar.ArrowLeft, () => StepSelection(-1));
            tools.Add("Next", IconBar.ArrowRight, () => StepSelection(1));
            tools.Add("HighLight", IconBar.Bulb, () => { rig.Highlight = !rig.Highlight; }, () => rig.Highlight);
            tools.Add("Locate", IconBar.Crosshair, () => Locate());
            tools.Add("Odd", IconBar.GridOdd, () => OddEven(0));
            tools.Add("Even", IconBar.GridEven, () => OddEven(1));
            tools.Add("Deselect", IconBar.GridEmpty, () => SetSelection(new List<int>()));
            tools.Add("Select All", IconBar.GridFull, () => SetSelection(AllIds()));
            tools.Add("Clear", IconBar.Eraser, () => { rig.ClearProgrammer(); RefreshFxList(); RebuildFamily(); });
            page.Controls.Add(tools);

            lblSel = Hint("");
            page.Controls.Add(lblSel);

            groupGrid = new GroupGrid();
            groupGrid.Width = W; groupGrid.Margin = new Padding(0, S(2), 0, 0);
            groupGrid.Selection = () => rig.Selection;
            groupGrid.GroupClicked = (g, ctrl) =>
            {
                var sel = ctrl ? new List<int>(rig.Selection) : new List<int>();
                foreach (int id in g.Ids) if (!sel.Contains(id)) sel.Add(id);
                SetSelection(sel);
            };
            groupGrid.EmptyClicked = slot =>
            {
                if (rig.Selection.Count == 0) return;
                string n = Prompt("Record group " + slot, "Group name:", "Group " + slot);
                if (n == null) return;
                var g = new Group(); g.Name = n; g.Number = slot; g.Ids = new List<int>(rig.Selection);
                groups.Add(g);
                RebuildGroups();
            };
            groupGrid.GroupMenu = (g, p) => GroupMenu(g, groupGrid, p);
            page.Controls.Add(groupGrid);
            page.Controls.Add(Hint("Tap a group to select it (Ctrl = add). Select fixtures, then tap an empty box to record a group. Right-click a group to edit it."));

            lblPresetHeader = Header("Presets");
            page.Controls.Add(lblPresetHeader);
            presetPanel = WrapFlow();
            page.Controls.Add(presetPanel);

            lblProg = Hint("");
            page.Controls.Add(lblProg);
            fxBox = BuildFxBox();
            return page;
        }

        FlowLayoutPanel WrapFlow()
        {
            var f = new FlowLayoutPanel(); f.AutoSize = true; f.WrapContents = true;
            f.MaximumSize = new Size(S(500), 0); f.Margin = new Padding(0, S(2), 0, S(2));
            return f;
        }

        List<int> AllIds()
        {
            lock (rig.Lock) return rig.Fixtures.OrderBy(f => f.Id).Select(f => f.Id).ToList();
        }

        void SetSelection(List<int> ids)
        {
            rig.Selection = ids;
            string t = ids.Count == 0 ? "Nothing selected — click fixture tiles (Ctrl = add, Shift = range, drag = box) or a group."
                                      : ids.Count + " selected: " + Compact(ids);
            lblSel.Text = t;
            fixView.Invalidate();
            if (groupGrid != null) groupGrid.Invalidate();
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
            string s = string.Join(", ", parts.ToArray());
            return s.Length > 120 ? s.Substring(0, 120) + "…" : s;
        }

        void StepSelection(int dir)
        {
            var all = AllIds();
            if (all.Count == 0) return;
            var sel = rig.Selection;
            int cur = sel.Count > 0 ? all.IndexOf(sel[sel.Count - 1]) : (dir > 0 ? -1 : 0);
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
            famBar.Invalidate();
            famPanel.SuspendLayout();
            var old = famPanel.Controls.Cast<Control>().ToList();
            famPanel.Controls.Clear();
            foreach (var c in old) if (c != fxBox) c.Dispose();

            var fixtures = SelectedFixtures();
            if (family == 4)
            {
                famPanel.Controls.Add(fxBox);
                RefreshFxList();
            }
            else if (fixtures.Count == 0)
            {
                if (family == 1) AddColorPicker(new List<int>());
                else famPanel.Controls.Add(Hint("No fixture selected — pick fixtures on the left or tap a group below."));
            }
            else
            {
                var ids = fixtures.Select(f => f.Id).ToList();
                if (family == 0) famPanel.Controls.Add(Flow(
                    Btn("Full", (s, e) => SetAndRefresh(ids, "Dimmer", 1)),
                    Btn("75%", (s, e) => SetAndRefresh(ids, "Dimmer", 0.75)),
                    Btn("50%", (s, e) => SetAndRefresh(ids, "Dimmer", 0.5)),
                    Btn("25%", (s, e) => SetAndRefresh(ids, "Dimmer", 0.25)),
                    Btn("Out", (s, e) => SetAndRefresh(ids, "Dimmer", 0))));
                if (family == 1) AddColorPicker(ids);
                if (family == 2) AddPositionPad(fixtures);

                var attrs = Attrs.All.Where(a => InFamily(a, family) && fixtures.Any(f => f.T.Attributes().Contains(a))).ToList();
                if (attrs.Count == 0) famPanel.Controls.Add(Hint("The selected fixtures have no " + FamNames[family].ToLower() + " parameters."));
                foreach (var a in attrs) AddParamRow(a, fixtures, ids);
            }
            famPanel.ResumeLayout();
            RebuildPresets();
        }

        void SetAndRefresh(List<int> ids, string attr, double v) { rig.Set(ids, attr, v); RebuildFamily(); }

        static string Fmt(double v) { return Math.Round(v * 100) + "%  (" + (int)Math.Round(v * 255) + ")"; }

        void AddParamRow(string attr, List<Fixture> fixtures, List<int> ids)
        {
            var first = fixtures.First(f => f.T.Attributes().Contains(attr));
            double v = rig.Current(first.Id, attr);
            bool inProg = fixtures.Any(f => rig.InProg(f.Id, attr));
            var name = Lbl(Attrs.Label(attr)); name.AutoSize = false; name.Width = S(110);
            name.ForeColor = inProg ? Color.FromArgb(255, 95, 95) : Theme.Text;
            var tb = Track(0, 1000); tb.Width = S(210); tb.SmallChange = 10; tb.LargeChange = 100;
            tb.Value = (int)Math.Round(Math.Max(0, Math.Min(1, v)) * 1000);
            var val = Lbl(Fmt(v)); val.AutoSize = false; val.Width = S(86);
            ComboBox cb = null;
            ChannelDef cd = first.T.Get(attr);
            tb.ValueChanged += (s, e) =>
            {
                if (paramLoading) return;
                double nv = tb.Value / 1000.0;
                rig.Set(ids, attr, nv);
                val.Text = Fmt(nv); name.ForeColor = Color.FromArgb(255, 95, 95);
                if (cb != null) { paramLoading = true; cb.SelectedIndex = RangeIndex(cd, nv); paramLoading = false; }
            };
            var rel = Btn("✕", (s, e) => { rig.Release(ids, attr); RebuildFamily(); });
            rel.Padding = new Padding(S(2), 0, S(2), 0);
            famPanel.Controls.Add(Flow(name, tb, val, rel));
            if (cd != null && cd.Ranges.Count > 0)
            {
                cb = Combo(cd.Ranges.Select(r => r.Name + "   (" + r.From + "–" + r.To + ")"));
                cb.Width = S(250);
                cb.SelectedIndex = RangeIndex(cd, v);
                cb.SelectedIndexChanged += (s, e) =>
                {
                    if (paramLoading || cb.SelectedIndex < 0) return;
                    double nv = cd.Ranges[cb.SelectedIndex].Mid;
                    rig.Set(ids, attr, nv);
                    paramLoading = true; tb.Value = (int)Math.Round(nv * 1000); paramLoading = false;
                    val.Text = Fmt(nv); name.ForeColor = Color.FromArgb(255, 95, 95);
                };
                famPanel.Controls.Add(Flow(Spacer(S(110)), cb));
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
            var wheel = new ColorWheel();
            wheel.Size = new Size(S(492), S(330));
            if (ids.Count > 0)
            {
                var fx0 = rig.ById(ids[0]);
                if (fx0 != null && fx0.T != null && fx0.T.HasRgb) wheel.SetRgb(rig.Current(fx0.Id, "Red"), rig.Current(fx0.Id, "Green"), rig.Current(fx0.Id, "Blue"));
                else wheel.SetRgb(1, 1, 1);
            }
            else wheel.SetRgb(1, 1, 1);
            wheel.Changed = (r, g, b) => { if (ids.Count > 0) rig.SetColor(ids, r, g, b); };
            wheel.Released = () => { if (ids.Count > 0) RebuildFamily(); };
            famPanel.Controls.Add(wheel);
            if (ids.Count == 0) return;
            var swatches = new[] {
                new { N = "Red", C = Color.FromArgb(255, 0, 0) }, new { N = "Orange", C = Color.FromArgb(255, 128, 0) },
                new { N = "Yellow", C = Color.FromArgb(255, 255, 0) }, new { N = "Green", C = Color.FromArgb(0, 255, 0) },
                new { N = "Cyan", C = Color.FromArgb(0, 255, 255) }, new { N = "Blue", C = Color.FromArgb(0, 0, 255) },
                new { N = "Purple", C = Color.FromArgb(128, 0, 255) }, new { N = "Magenta", C = Color.FromArgb(255, 0, 255) },
                new { N = "Pink", C = Color.FromArgb(255, 100, 180) }, new { N = "Warm", C = Color.FromArgb(255, 190, 110) },
                new { N = "White", C = Color.FromArgb(255, 255, 255) },
            };
            var f = WrapFlow();
            foreach (var sw in swatches)
            {
                var c = sw.C;
                var b = Btn("", (s, e) => { rig.SetColor(ids, c.R / 255.0, c.G / 255.0, c.B / 255.0); RebuildFamily(); });
                b.AutoSize = false; b.Size = new Size(S(36), S(26)); b.BackColor = c;
                new ToolTip().SetToolTip(b, sw.N);
                f.Controls.Add(b);
            }
            f.Controls.Add(Btn("Pick…", (s, e) =>
            {
                using (var d = new ColorDialog())
                {
                    d.FullOpen = true;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    rig.SetColor(ids, d.Color.R / 255.0, d.Color.G / 255.0, d.Color.B / 255.0);
                    RebuildFamily();
                }
            }));
            famPanel.Controls.Add(f);
        }

        void AddPositionPad(List<Fixture> fixtures)
        {
            var movers = fixtures.Where(x => x.T.Has("Pan") || x.T.Has("Tilt")).ToList();
            if (movers.Count == 0) return;
            var pad = new XYPad();
            pad.Size = new Size(S(220), S(220));
            pad.X = rig.Current(movers[0].Id, "Pan"); pad.Y = rig.Current(movers[0].Id, "Tilt");
            var ids = movers.Select(m => m.Id).ToList();
            pad.Moved += (x, y) => ApplyPosition(ids, x, y);
            pad.Released += () => RebuildFamily();
            var fan = Track(-100, 100); fan.Width = S(160); fan.Value = posFan;
            var fanLbl = Lbl("Fan " + posFan);
            fan.ValueChanged += (s, e) => { posFan = fan.Value; fanLbl.Text = "Fan " + posFan; ApplyPosition(ids, pad.X, pad.Y); };
            var side = new FlowLayoutPanel(); side.FlowDirection = FlowDirection.TopDown; side.AutoSize = true; side.WrapContents = false;
            side.Controls.Add(Btn("Center", (s, e) => { pad.X = 0.5; pad.Y = 0.5; pad.Invalidate(); ApplyPosition(ids, 0.5, 0.5); RebuildFamily(); }));
            side.Controls.Add(fanLbl);
            side.Controls.Add(fan);
            side.Controls.Add(Hint("Drag in the pad: left/right = pan, up/down = tilt. Fan spreads pan across the selection.", S(170)));
            famPanel.Controls.Add(Flow(pad, side));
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
            var box = new FlowLayoutPanel(); box.FlowDirection = FlowDirection.TopDown; box.AutoSize = true; box.WrapContents = false;
            var g = Grid();
            cbFxType = Combo(FxDef.Types); cbFxType.SelectedIndex = 0;
            AddRow(g, null, "Effect", cbFxType);
            tbFxSpeed = Track(5, 400); tbFxSpeed.Value = 50; lblFxSpeed = Lbl("");
            AddRow(g, null, "Speed", Flow(tbFxSpeed, lblFxSpeed));
            tbFxSize = Track(0, 100); tbFxSize.Value = 100; lblFxSize = Lbl("");
            AddRow(g, null, "Size", Flow(tbFxSize, lblFxSize));
            tbFxSpread = Track(0, 100); tbFxSpread.Value = 100; lblFxSpread = Lbl("");
            AddRow(g, null, "Spread", Flow(tbFxSpread, lblFxSpread));
            EventHandler upd = (s, e) =>
            {
                lblFxSpeed.Text = (tbFxSpeed.Value / 100.0).ToString("0.00") + " Hz";
                lblFxSize.Text = tbFxSize.Value + "%";
                lblFxSpread.Text = tbFxSpread.Value + "%";
            };
            tbFxSpeed.ValueChanged += upd; tbFxSize.ValueChanged += upd; tbFxSpread.ValueChanged += upd;
            upd(null, null);
            box.Controls.Add(g);
            box.Controls.Add(Btn("Apply to selection", (s, e) => ApplyFx()));
            box.Controls.Add(Lbl("Running in programmer:"));
            lbFx = new ListBox();
            lbFx.Size = new Size(S(470), S(110));
            lbFx.BackColor = Theme.Input; lbFx.ForeColor = Theme.Text; lbFx.BorderStyle = BorderStyle.FixedSingle;
            box.Controls.Add(lbFx);
            box.Controls.Add(Flow(
                Btn("Remove", (s, e) =>
                {
                    int i = lbFx.SelectedIndex;
                    if (i < 0) return;
                    lock (rig.Lock) if (i < rig.ProgFx.Count) rig.ProgFx.RemoveAt(i);
                    RefreshFxList();
                }),
                Btn("Clear all FX", (s, e) => { lock (rig.Lock) rig.ProgFx.Clear(); RefreshFxList(); })));
            box.Controls.Add(Hint("Spread offsets each fixture in selection order: 100% = one full wave across the selection " +
                                  "(a chase), 0% = all in sync."));
            return box;
        }

        void ApplyFx()
        {
            var sel = rig.Selection;
            if (sel.Count == 0) { MessageBox.Show(this, "Select fixtures first."); return; }
            var fx = new FxDef();
            fx.Type = (string)cbFxType.SelectedItem;
            fx.Speed = tbFxSpeed.Value / 100.0;
            fx.Size = tbFxSize.Value / 100.0;
            fx.Spread = tbFxSpread.Value / 100.0;
            fx.Ids = new List<int>(sel);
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
            groupGrid.Invalidate();
        }

        void GroupMenu(Group g, Control c, Point p)
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Overwrite with selection", null, (s, e) => { if (rig.Selection.Count > 0) { g.Ids = new List<int>(rig.Selection); groupGrid.Invalidate(); } });
            m.Items.Add("Rename…", null, (s, e) => { string n = Prompt("Rename group", "Name:", g.Name); if (n != null) { g.Name = n; RebuildGroups(); } });
            m.Items.Add("Colour…", null, (s, e) =>
            {
                using (var d = new ColorDialog())
                {
                    d.FullOpen = true;
                    if (g.Color != 0) d.Color = Color.FromArgb(g.Color);
                    if (d.ShowDialog(this) == DialogResult.OK) { g.Color = d.Color.ToArgb(); RebuildGroups(); }
                }
            });
            m.Items.Add("No colour", null, (s, e) => { g.Color = 0; RebuildGroups(); });
            m.Items.Add("Delete", null, (s, e) => { groups.Remove(g); RebuildGroups(); });
            m.Show(c, p);
        }

        void RebuildPresets()
        {
            if (presetPanel == null) return;
            presetPanel.SuspendLayout();
            foreach (Control c in presetPanel.Controls.Cast<Control>().ToList()) c.Dispose();
            presetPanel.Controls.Clear();
            bool show = family < 4;
            lblPresetHeader.Visible = presetPanel.Visible = show;
            if (show)
            {
                var fam = (Family)family;
                lblPresetHeader.Text = FamNames[family] + " presets";
                foreach (var p in presets.Where(x => x.Family == fam))
                {
                    var pr = p;
                    var b = Btn(p.Name, (s, e) =>
                    {
                        var sel = rig.Selection;
                        rig.Load(pr.Values, sel.Count > 0 ? sel : null);
                        RebuildFamily();
                    });
                    b.BackColor = Color.FromArgb(40, 70, 70);
                    b.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) PresetMenu(pr, (Control)s, e.Location); };
                    presetPanel.Controls.Add(b);
                }
                presetPanel.Controls.Add(Btn("+ Record preset", (s, e) => RecordPreset(null)));
            }
            presetPanel.ResumeLayout();
        }

        void RecordPreset(Preset existing)
        {
            var sel = new HashSet<int>(rig.Selection);
            int fam = family;
            var vals = rig.Snapshot((id, a) => sel.Contains(id) && InFamily(a, fam));
            if (vals.Count == 0)
            {
                MessageBox.Show(this, "Select fixtures and set some " + FamNames[fam].ToLower() + " values first — those get stored in the preset.");
                return;
            }
            if (existing != null) { existing.Values = vals; return; }
            string n = Prompt("New preset", "Preset name:", FamNames[fam] + " " + (presets.Count(p => (int)p.Family == fam) + 1));
            if (n == null) return;
            var pr = new Preset(); pr.Name = n; pr.Family = (Family)fam; pr.Values = vals;
            presets.Add(pr);
            RebuildPresets();
        }

        void PresetMenu(Preset p, Control c, Point pt)
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Overwrite with programmer", null, (s, e) => RecordPreset(p));
            m.Items.Add("Rename…", null, (s, e) => { string n = Prompt("Rename preset", "Name:", p.Name); if (n != null) { p.Name = n; RebuildPresets(); } });
            m.Items.Add("Delete", null, (s, e) => { presets.Remove(p); RebuildPresets(); });
            m.Show(c, pt);
        }

        string Prompt(string title, string label, string def)
        {
            using (var d = new DialogForm(title))
            {
                var tb = Txt(S(260)); tb.Text = def;
                d.AddRow(label, tb);
                d.Shown += (s, e) => { tb.SelectAll(); tb.Focus(); };
                if (d.ShowDialog(this) != DialogResult.OK || tb.Text.Trim().Length == 0) return null;
                return tb.Text.Trim();
            }
        }

        // ============================================================ Patch page
        Control BuildPatchPage()
        {
            var page = Page();
            page.Controls.Add(Header("Fixtures"));
            page.Controls.Add(Flow(
                Btn("Add fixtures…", (s, e) => AddFixtures()),
                Btn("Edit…", (s, e) => EditFixture()),
                Btn("Delete", (s, e) => DeleteFixtures()),
                Btn("Fixture types…", (s, e) => { using (var d = new FixtureTypesDialog(this)) d.ShowDialog(this); RefreshPatchList(); })));
            page.Controls.Add(Flow(
                Btn("Import ONYX show…", (s, e) => ImportOnyxShow()),
                Btn("Import Onyx / MA3 patch…", (s, e) => ImportPatch())));
            page.Controls.Add(Flow(
                Btn("Add demo rig", (s, e) => AddDemoRig())));

            lvFix = new ListView();
            lvFix.View = View.Details; lvFix.FullRowSelect = true; lvFix.MultiSelect = true; lvFix.HideSelection = false;
            lvFix.BackColor = Theme.Input; lvFix.ForeColor = Theme.Text; lvFix.BorderStyle = BorderStyle.FixedSingle;
            lvFix.Size = new Size(S(500), S(380));
            lvFix.Columns.Add("ID", S(46)); lvFix.Columns.Add("Name", S(120)); lvFix.Columns.Add("Type", S(190));
            lvFix.Columns.Add("Patch", S(70)); lvFix.Columns.Add("Map", S(56));
            lvFix.OwnerDraw = true;
            lvFix.DrawColumnHeader += (s, e) =>
            {
                using (var b = new SolidBrush(Theme.Button)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, lvFix.Font, e.Bounds, Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            lvFix.DrawItem += (s, e) => { e.DrawDefault = true; };
            lvFix.DrawSubItem += (s, e) => { e.DrawDefault = true; };
            lvFix.DoubleClick += (s, e) => EditFixture();
            lvFix.SelectedIndexChanged += (s, e) =>
            {
                var ids = lvFix.SelectedItems.Cast<ListViewItem>().Select(i => (int)i.Tag).ToList();
                if (ids.Count > 0) { rig.Selection = ids; fixView.Invalidate(); }
            };
            page.Controls.Add(lvFix);
            lblPatchSummary = Hint("");
            page.Controls.Add(lblPatchSummary);
            page.Controls.Add(Hint("Patch is Universe.Address (e.g. 5.001). The LED matrix uses its own universes (Setup tab), so put " +
                                   "fixtures on other universes. Map X/Y makes an RGB fixture take its color from that pixel of the matrix " +
                                   "(pixel-mapping video onto fixtures)."));
            return page;
        }

        void RefreshPatchList()
        {
            if (lvFix == null) return;
            List<Fixture> list;
            lock (rig.Lock) { rig.Resolve(); list = rig.Fixtures.OrderBy(f => f.Id).ToList(); }
            lvFix.BeginUpdate();
            lvFix.Items.Clear();
            foreach (var f in list)
            {
                var it = new ListViewItem(f.Id.ToString());
                it.SubItems.Add(f.Name);
                it.SubItems.Add(f.T != null ? f.T.Key : "⚠ missing: " + f.Type);
                it.SubItems.Add(f.Universe + "." + f.Address.ToString("000"));
                it.SubItems.Add(f.Mapped ? f.MapX + "," + f.MapY : "");
                it.Tag = f.Id;
                if (f.T == null) it.ForeColor = Color.FromArgb(255, 170, 60);
                lvFix.Items.Add(it);
            }
            lvFix.EndUpdate();
            lblPatchSummary.Text = PatchSummary(list);
            fixView.Invalidate();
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
            if (unis.Count > 0) s += " on universe" + (unis.Count > 1 ? "s " : " ") + string.Join(", ", unis.Select(u => u.ToString()).ToArray());
            int missing = list.Count(f => f.T == null);
            if (missing > 0) s += "\n⚠ " + missing + " fixture(s) have a type that isn't in the library — open Fixture types… or Edit them.";
            if (conflicts.Count > 0) s += "\n⚠ " + string.Join("\n⚠ ", conflicts.ToArray());
            return s;
        }

        int NextFreeId()
        {
            lock (rig.Lock) return rig.Fixtures.Count == 0 ? 1 : rig.Fixtures.Max(f => f.Id) + 1;
        }

        // first universe/address after everything already patched (and after the matrix)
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

        void AddFixtures()
        {
            var types = Library.All.OrderBy(t => t.Key).ToList();
            using (var d = new DialogForm("Add fixtures"))
            {
                var cbType = Combo(types.Select(t => t.Key + "  · " + t.Footprint + "ch")); cbType.Width = S(330);
                cbType.SelectedIndex = 0;
                var nQty = Num(1, 512, S(80)); nQty.Value = 1;
                var nId = Num(1, 99999, S(80)); nId.Value = NextFreeId();
                var tbName = Txt(S(200));
                var nUni = Num(0, 63999, S(80)); var nAddr = Num(1, 512, S(80));
                var chkMap = Chk("Pixel-map across the LED matrix (one row)");
                var nRow = Num(0, 511, S(70));
                Action refresh = () =>
                {
                    var t = types[cbType.SelectedIndex];
                    tbName.Text = t.Name;
                    int u, a; NextFreeAddress(t.Footprint, out u, out a);
                    nUni.Value = u; nAddr.Value = a;
                };
                cbType.SelectedIndexChanged += (s, e) => refresh();
                refresh();
                d.AddRow("Type", cbType);
                d.AddRow("Quantity", nQty);
                d.AddRow("First ID", nId);
                d.AddRow("Name", tbName);
                d.AddRow("Universe", nUni);
                d.AddRow("Address", nAddr);
                d.AddRow("", chkMap);
                d.AddRow("Matrix row (Y)", nRow);
                if (d.ShowDialog(this) != DialogResult.OK) return;

                var type = types[cbType.SelectedIndex];
                int qty = (int)nQty.Value, id = (int)nId.Value, uni = (int)nUni.Value, addr = (int)nAddr.Value;
                var p = engine.Patch;
                var added = new List<Fixture>();
                lock (rig.Lock)
                {
                    var ids = new HashSet<int>(rig.Fixtures.Select(f => f.Id));
                    for (int i = 0; i < qty; i++)
                    {
                        while (ids.Contains(id)) id++;
                        if (addr + type.Footprint - 1 > 512) { uni++; addr = 1; }
                        var f = new Fixture();
                        f.Id = id; f.Name = qty > 1 ? tbName.Text + " " + (i + 1) : tbName.Text;
                        f.Type = type.Key; f.Universe = uni; f.Address = addr; f.T = type;
                        if (chkMap.Checked)
                        {
                            f.MapX = Math.Min(p.Width - 1, (int)((i + 0.5) * p.Width / qty));
                            f.MapY = Math.Min(p.Height - 1, (int)nRow.Value);
                        }
                        rig.Fixtures.Add(f); added.Add(f); ids.Add(id);
                        id++; addr += type.Footprint;
                    }
                }
                RefreshPatchList();
                SetSelection(added.Select(f => f.Id).ToList());
            }
        }

        void EditFixture()
        {
            if (lvFix.SelectedItems.Count == 0) return;
            int fid = (int)lvFix.SelectedItems[0].Tag;
            Fixture f;
            lock (rig.Lock) f = rig.ById(fid);
            if (f == null) return;
            var types = Library.All.OrderBy(t => t.Key).ToList();
            using (var d = new DialogForm("Edit fixture " + f.Id))
            {
                var nId = Num(1, 99999, S(80)); nId.Value = f.Id;
                var tbName = Txt(S(220)); tbName.Text = f.Name;
                var cbType = Combo(types.Select(t => t.Key)); cbType.Width = S(330);
                int ti = types.FindIndex(t => t.Key == f.Type);
                if (ti < 0) { cbType.Items.Add("⚠ " + f.Type + " (missing)"); cbType.SelectedIndex = cbType.Items.Count - 1; }
                else cbType.SelectedIndex = ti;
                var nUni = Num(0, 63999, S(80)); nUni.Value = f.Universe;
                var nAddr = Num(1, 512, S(80)); nAddr.Value = Math.Max(1, Math.Min(512, f.Address));
                var nMx = Num(-1, 511, S(70)); nMx.Value = Math.Max(-1, Math.Min(511, f.MapX));
                var nMy = Num(-1, 511, S(70)); nMy.Value = Math.Max(-1, Math.Min(511, f.MapY));
                var chkIp = Chk("Invert pan"); chkIp.Checked = f.InvertPan;
                var chkIt = Chk("Invert tilt"); chkIt.Checked = f.InvertTilt;
                d.AddRow("ID", nId);
                d.AddRow("Name", tbName);
                d.AddRow("Type", cbType);
                d.AddRow("Universe", nUni);
                d.AddRow("Address", nAddr);
                d.AddRow("Map X / Y", Flow(nMx, nMy, Lbl("(-1 = not mapped)")));
                d.AddRow("", Flow(chkIp, chkIt));
                if (d.ShowDialog(this) != DialogResult.OK) return;
                lock (rig.Lock)
                {
                    int newId = (int)nId.Value;
                    if (newId != f.Id && rig.Fixtures.Any(x => x.Id == newId)) { MessageBox.Show(this, "ID " + newId + " is already used."); return; }
                    f.Id = newId; f.Name = tbName.Text;
                    if (cbType.SelectedIndex < types.Count) f.Type = types[cbType.SelectedIndex].Key;
                    f.Universe = (int)nUni.Value; f.Address = (int)nAddr.Value;
                    f.MapX = (int)nMx.Value; f.MapY = (int)nMy.Value;
                    f.InvertPan = chkIp.Checked; f.InvertTilt = chkIt.Checked;
                }
                RefreshPatchList();
            }
        }

        void DeleteFixtures()
        {
            var ids = lvFix.SelectedItems.Cast<ListViewItem>().Select(i => (int)i.Tag).ToList();
            if (ids.Count == 0) return;
            if (MessageBox.Show(this, "Delete " + ids.Count + " fixture(s) from the patch?", "Delete", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            lock (rig.Lock)
            {
                rig.Fixtures.RemoveAll(f => ids.Contains(f.Id));
                foreach (int id in ids) rig.Prog.Remove(id);
            }
            rig.Selection = new List<int>();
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
                        var f = new Fixture { Id = id, Name = it.N + " " + (i + 1), Type = t.Key, Universe = uni, Address = addr, T = t };
                        rig.Fixtures.Add(f); added.Add(id);
                        id++; addr += t.Footprint;
                    }
            }
            var g = new Group { Name = "Pars", Ids = added.Take(8).ToList() }; groups.Add(g);
            groups.Add(new Group { Name = "Spots", Ids = added.Skip(8).Take(4).ToList() });
            groups.Add(new Group { Name = "Washes", Ids = added.Skip(12).Take(4).ToList() });
            RebuildGroups();
            RefreshPatchList();
        }
    }

    // ---------------------------------------------------------------- simple dialog with label/control rows
    class DialogForm : Form
    {
        readonly TableLayoutPanel grid;
        public DialogForm(string title)
        {
            Text = title;
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Panel; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(Theme.S(12));
            var outer = new FlowLayoutPanel(); outer.FlowDirection = FlowDirection.TopDown; outer.AutoSize = true; outer.WrapContents = false;
            grid = new TableLayoutPanel(); grid.ColumnCount = 2; grid.AutoSize = true;
            outer.Controls.Add(grid);
            var ok = new Button(); ok.Text = "OK"; ok.DialogResult = DialogResult.OK;
            var cancel = new Button(); cancel.Text = "Cancel"; cancel.DialogResult = DialogResult.Cancel;
            foreach (var b in new[] { ok, cancel })
            {
                b.FlatStyle = FlatStyle.Flat; b.BackColor = Theme.Button; b.ForeColor = Theme.Text;
                b.FlatAppearance.BorderColor = Theme.Border; b.Size = new Size(Theme.S(90), Theme.S(30));
            }
            ok.BackColor = Theme.Accent;
            var bar = new FlowLayoutPanel(); bar.AutoSize = true; bar.Margin = new Padding(0, Theme.S(10), 0, 0);
            bar.Controls.Add(ok); bar.Controls.Add(cancel);
            outer.Controls.Add(bar);
            Controls.Add(outer);
            AcceptButton = ok; CancelButton = cancel;
        }

        public void AddRow(string label, Control c)
        {
            var l = new Label(); l.Text = label; l.AutoSize = true; l.ForeColor = Theme.Dim;
            l.Margin = new Padding(Theme.S(3), Theme.S(8), Theme.S(12), 0);
            int r = grid.Controls.Count / 2;
            grid.Controls.Add(l, 0, r); grid.Controls.Add(c, 1, r);
        }
    }

    // ---------------------------------------------------------------- fixture type library editor
    class FixtureTypesDialog : Form
    {
        readonly ListBox lb;
        List<FixtureType> list;
        readonly MainForm owner;

        public FixtureTypesDialog(MainForm owner)
        {
            this.owner = owner;
            Text = "Fixture types";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Panel; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Size = new Size(Theme.S(620), Theme.S(520));
            lb = new ListBox(); lb.Dock = DockStyle.Fill; lb.BackColor = Theme.Input; lb.ForeColor = Theme.Text; lb.BorderStyle = BorderStyle.None;
            lb.DoubleClick += (s, e) => Edit(false);
            var bar = new FlowLayoutPanel(); bar.Dock = DockStyle.Bottom; bar.Height = Theme.S(44); bar.Padding = new Padding(Theme.S(6));
            bar.Controls.Add(B("New…", (s, e) => New()));
            bar.Controls.Add(B("Copy…", (s, e) => Edit(true)));
            bar.Controls.Add(B("Edit…", (s, e) => Edit(false)));
            bar.Controls.Add(B("Delete", (s, e) => Delete()));
            bar.Controls.Add(B("Close", (s, e) => Close()));
            Controls.Add(lb); Controls.Add(bar);
            Fill();
        }

        static Button B(string t, EventHandler h)
        {
            var b = new Button(); b.Text = t; b.FlatStyle = FlatStyle.Flat; b.BackColor = Theme.Button; b.ForeColor = Theme.Text;
            b.FlatAppearance.BorderColor = Theme.Border; b.AutoSize = true; b.Click += h; return b;
        }

        void Fill()
        {
            list = Library.All.OrderBy(t => t.BuiltIn).ThenBy(t => t.Key).ToList();
            lb.Items.Clear();
            foreach (var t in list) lb.Items.Add(t.Key + "   ·  " + t.Footprint + "ch" + (t.BuiltIn ? "   (built-in)" : ""));
        }

        void New()
        {
            var t = new FixtureType(); t.Manufacturer = "Custom"; t.Name = "New fixture"; t.Mode = "";
            t.Channels.Add(new ChannelDef { Attr = "Dimmer" });
            if (new FixtureTypeEditor(t, null).ShowDialog(this) == DialogResult.OK) Fill();
        }

        void Edit(bool copy)
        {
            int i = lb.SelectedIndex;
            if (i < 0) return;
            var t = list[i];
            if (t.BuiltIn && !copy) { MessageBox.Show(this, "Built-in types can't be changed. Use Copy… to make your own version."); return; }
            var c = t.Clone();
            if (copy) { c.Manufacturer = t.BuiltIn ? "Custom" : t.Manufacturer; c.Mode = (t.Mode + " copy").Trim(); }
            if (new FixtureTypeEditor(c, copy ? null : t.Key).ShowDialog(this) == DialogResult.OK) { Fill(); owner.OnTypesChanged(); }
        }

        void Delete()
        {
            int i = lb.SelectedIndex;
            if (i < 0) return;
            var t = list[i];
            if (t.BuiltIn) { MessageBox.Show(this, "Built-in types can't be deleted."); return; }
            if (MessageBox.Show(this, "Delete fixture type \"" + t.Key + "\"?", "Delete", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Library.User.RemoveAll(u => u.Key == t.Key);
            Library.SaveUser();
            Fill(); owner.OnTypesChanged();
        }
    }

    class FixtureTypeEditor : Form
    {
        readonly FixtureType t;
        readonly string originalKey;
        readonly TextBox tbMan, tbName, tbMode;
        readonly DataGridView grid;

        public FixtureTypeEditor(FixtureType type, string originalKey)
        {
            t = type; this.originalKey = originalKey;
            Text = "Fixture type";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Panel; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Size = new Size(Theme.S(900), Theme.S(600));

            var top = new FlowLayoutPanel(); top.Dock = DockStyle.Top; top.Height = Theme.S(44); top.Padding = new Padding(Theme.S(6));
            tbMan = T(t.Manufacturer, 150); tbName = T(t.Name, 200); tbMode = T(t.Mode, 120);
            top.Controls.Add(L("Manufacturer")); top.Controls.Add(tbMan);
            top.Controls.Add(L("Name")); top.Controls.Add(tbName);
            top.Controls.Add(L("Mode")); top.Controls.Add(tbMode);

            grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.BackgroundColor = Theme.Input; grid.GridColor = Theme.Border; grid.BorderStyle = BorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Button; grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Text;
            grid.DefaultCellStyle.BackColor = Theme.Input; grid.DefaultCellStyle.ForeColor = Theme.Text;
            grid.DefaultCellStyle.SelectionBackColor = Theme.Accent;
            grid.RowHeadersDefaultCellStyle.BackColor = Theme.Button;
            grid.RowHeadersWidth = Theme.S(50);
            var cAttr = new DataGridViewComboBoxColumn(); cAttr.HeaderText = "Attribute"; cAttr.Items.AddRange(Attrs.All); cAttr.Width = Theme.S(120);
            cAttr.FlatStyle = FlatStyle.Flat;
            var cFine = new DataGridViewCheckBoxColumn(); cFine.HeaderText = "16-bit"; cFine.Width = Theme.S(55);
            var cLow = new DataGridViewCheckBoxColumn(); cLow.HeaderText = "Fine of"; cLow.Width = Theme.S(55);
            cLow.ToolTipText = "This channel is the fine (low byte) channel of the attribute, e.g. Pan fine";
            var cDef = new DataGridViewTextBoxColumn(); cDef.HeaderText = "Default"; cDef.Width = Theme.S(65);
            var cHi = new DataGridViewTextBoxColumn(); cHi.HeaderText = "Highlight"; cHi.Width = Theme.S(70);
            var cRng = new DataGridViewTextBoxColumn(); cRng.HeaderText = "Ranges  (Name:from-to; Name:from-to …)"; cRng.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            grid.Columns.AddRange(new DataGridViewColumn[] { cAttr, cFine, cLow, cDef, cHi, cRng });
            foreach (var c in t.Channels)
                grid.Rows.Add(c.Attr, c.Fine, c.Low, c.Default.ToString(), c.Highlight >= 0 ? c.Highlight.ToString() : "", c.RangesText);
            grid.RowPostPaint += (s, e) =>
            {
                if (e.RowIndex >= grid.Rows.Count - 1) return;
                int ch = 1;
                for (int i = 0; i < e.RowIndex; i++) ch += Convert.ToBoolean(grid.Rows[i].Cells[1].Value ?? false) ? 2 : 1;
                TextRenderer.DrawText(e.Graphics, ch.ToString(), grid.Font, new Rectangle(e.RowBounds.X, e.RowBounds.Y, grid.RowHeadersWidth - 4, e.RowBounds.Height),
                    Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            };

            var bar = new FlowLayoutPanel(); bar.Dock = DockStyle.Bottom; bar.Height = Theme.S(46); bar.Padding = new Padding(Theme.S(6));
            bar.Controls.Add(Bt("▲ Up", (s, e) => MoveRow(-1)));
            bar.Controls.Add(Bt("▼ Down", (s, e) => MoveRow(1)));
            bar.Controls.Add(L("Rows are in DMX channel order; the number on the left is the channel. Default/Highlight are 0-255."));
            var save = Bt("Save", (s, e) => Save()); save.BackColor = Theme.Accent;
            bar.Controls.Add(save);
            bar.Controls.Add(Bt("Cancel", (s, e) => { DialogResult = DialogResult.Cancel; Close(); }));

            Controls.Add(grid); Controls.Add(top); Controls.Add(bar);
        }

        static Label L(string s) { var l = new Label(); l.Text = s; l.AutoSize = true; l.ForeColor = Theme.Dim; l.Margin = new Padding(Theme.S(6), Theme.S(8), Theme.S(2), 0); return l; }
        static TextBox T(string v, int w) { var t = new TextBox(); t.Text = v; t.Width = Theme.S(w); t.BackColor = Theme.Input; t.ForeColor = Theme.Text; t.BorderStyle = BorderStyle.FixedSingle; return t; }
        static Button Bt(string s, EventHandler h)
        {
            var b = new Button(); b.Text = s; b.AutoSize = true; b.FlatStyle = FlatStyle.Flat; b.BackColor = Theme.Button; b.ForeColor = Theme.Text;
            b.FlatAppearance.BorderColor = Theme.Border; b.Click += h; return b;
        }

        void MoveRow(int dir)
        {
            if (grid.CurrentRow == null) return;
            int i = grid.CurrentRow.Index, j = i + dir;
            if (i >= grid.Rows.Count - 1 || j < 0 || j >= grid.Rows.Count - 1) return;
            var row = grid.Rows[i];
            grid.Rows.RemoveAt(i);
            grid.Rows.Insert(j, row);
            grid.CurrentCell = grid.Rows[j].Cells[0];
        }

        void Save()
        {
            grid.EndEdit();
            var chs = new List<ChannelDef>();
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (r.IsNewRow) continue;
                string attr = r.Cells[0].Value as string;
                if (string.IsNullOrEmpty(attr)) continue;
                var c = new ChannelDef();
                c.Attr = attr;
                c.Fine = Convert.ToBoolean(r.Cells[1].Value ?? false);
                c.Low = !c.Fine && Convert.ToBoolean(r.Cells[2].Value ?? false);
                int v;
                c.Default = int.TryParse(Convert.ToString(r.Cells[3].Value), out v) ? Math.Max(0, Math.Min(255, v)) : 0;
                c.Highlight = int.TryParse(Convert.ToString(r.Cells[4].Value), out v) ? Math.Max(0, Math.Min(255, v)) : -1;
                c.Ranges = ChannelDef.ParseRanges(Convert.ToString(r.Cells[5].Value));
                chs.Add(c);
            }
            if (chs.Count == 0) { MessageBox.Show(this, "Add at least one channel."); return; }
            if (tbName.Text.Trim().Length == 0) { MessageBox.Show(this, "Give the fixture a name."); return; }
            t.Manufacturer = tbMan.Text.Trim(); t.Name = tbName.Text.Trim(); t.Mode = tbMode.Text.Trim();
            t.Channels = chs;
            var clash = Library.Find(t.Key);
            if (clash != null && t.Key != originalKey)
            {
                if (clash.BuiltIn) { MessageBox.Show(this, "A built-in type already has that name/mode."); return; }
                if (MessageBox.Show(this, "Replace the existing type \"" + t.Key + "\"?", "Replace", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            }
            if (originalKey != null && originalKey != t.Key) Library.User.RemoveAll(u => u.Key == originalKey);
            Library.AddOrReplace(t);
            if (originalKey != null && originalKey != t.Key) MainForm.RenamedType = new[] { originalKey, t.Key };
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // ---------------------------------------------------------------- pan/tilt pad
    class XYPad : Control
    {
        public double X = 0.5, Y = 0.5;
        public event Action<double, double> Moved;
        public event Action Released;

        public XYPad()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Input; Cursor = Cursors.Cross;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Border))
            {
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
                g.DrawLine(p, Width / 2, 0, Width / 2, Height); g.DrawLine(p, 0, Height / 2, Width, Height / 2);
            }
            float x = (float)(X * (Width - 1)), y = (float)(Y * (Height - 1));
            using (var p = new Pen(Color.FromArgb(120, Theme.Accent))) { g.DrawLine(p, x, 0, x, Height); g.DrawLine(p, 0, y, Width, y); }
            using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, x - 7, y - 7, 14, 14);
            TextRenderer.DrawText(g, "Pan " + Math.Round(X * 100) + "%  Tilt " + Math.Round(Y * 100) + "%", Font, new Point(4, 4), Theme.Dim);
        }

        void Update(MouseEventArgs e)
        {
            X = Math.Max(0, Math.Min(1, e.X / (double)(Width - 1)));
            Y = Math.Max(0, Math.Min(1, e.Y / (double)(Height - 1)));
            Invalidate();
            if (Moved != null) Moved(X, Y);
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Update(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Update(e); }
        protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Released != null) Released(); }
    }

    // ---------------------------------------------------------------- fixture tiles
    class FixtureView : Panel
    {
        public Rig Rig;
        public Action<List<int>> SelectionChanged;
        int lastClicked = -1;
        Point? bandStart;
        Rectangle band;

        public FixtureView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(14, 14, 17);
            AutoScroll = true;
        }

        int TileW { get { return Theme.S(84); } }
        int TileH { get { return Theme.S(92); } }
        int Gap { get { return Theme.S(8); } }
        int Cols { get { return Math.Max(1, (ClientSize.Width - Gap) / (TileW + Gap)); } }

        public bool GridLayout;   // user override: ignore the stage plan
        readonly ToolTip tip = new ToolTip();
        int tipFor = -1;

        bool PlanMode(List<Fixture> list) { return !GridLayout && list.Count(f => f.OnPlan) >= 2; }

        List<Fixture> Snapshot()
        {
            lock (Rig.Lock) return Rig.Fixtures.OrderBy(f => f.Id).ToList();
        }

        Rectangle TileRect(int i)
        {
            int c = i % Cols, r = i / Cols;
            return new Rectangle(Gap + c * (TileW + Gap) + AutoScrollPosition.X, Gap + Theme.S(4) + r * (TileH + Gap) + AutoScrollPosition.Y, TileW, TileH);
        }

        // tile rectangles in list order: a grid, or the ONYX stage plan scaled to fit (unplaced fixtures in a strip below)
        Rectangle[] TileLayout(List<Fixture> list)
        {
            var rects = new Rectangle[list.Count];
            if (!PlanMode(list))
            {
                for (int i = 0; i < list.Count; i++) rects[i] = TileRect(i);
                return rects;
            }
            var placed = list.Where(f => f.OnPlan).ToList();
            var loose = list.Where(f => !f.OnPlan).ToList();
            int W = ClientSize.Width, H = ClientSize.Height, m = Theme.S(8);
            // typical spacing between neighbours (plan units)
            var nn = placed.Select(a => placed.Where(b => b != a).Select(b => Math.Sqrt((a.PlanX - b.PlanX) * (a.PlanX - b.PlanX) + (a.PlanY - b.PlanY) * (a.PlanY - b.PlanY)))
                                              .DefaultIfEmpty(1).Min()).OrderBy(d => d).ToList();
            double spacing = Math.Max(0.01, nn[nn.Count / 2]);
            float x0 = placed.Min(f => f.PlanX), x1 = placed.Max(f => f.PlanX), y0 = placed.Min(f => f.PlanY), y1 = placed.Max(f => f.PlanY);
            int strip = 0, sTile = Theme.S(46);
            if (loose.Count > 0) { int per = Math.Max(1, (W - m) / (sTile + Theme.S(4))); strip = ((loose.Count + per - 1) / per) * (sTile + Theme.S(4)) + Theme.S(22); }
            int tile = Theme.S(60);
            double scale = 1;
            for (int pass = 0; pass < 3; pass++)
            {
                double sx = (W - 2 * m - tile) / Math.Max(0.01, x1 - x0), sy = (H - strip - 2 * m - tile) / Math.Max(0.01, y1 - y0);
                scale = Math.Max(0.01, Math.Min(sx, sy));
                tile = (int)Math.Max(Theme.S(26), Math.Min(Theme.S(84), spacing * scale * 0.92));
            }
            double usedW = (x1 - x0) * scale + tile, usedH = (y1 - y0) * scale + tile;
            int ox = (int)((W - usedW) / 2), oy = (int)((H - strip - usedH) / 2);
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                if (!f.OnPlan) continue;
                rects[i] = new Rectangle(ox + (int)((f.PlanX - x0) * scale), oy + (int)((f.PlanY - y0) * scale), tile, tile);
            }
            int k = 0, per2 = Math.Max(1, (W - m) / (sTile + Theme.S(4)));
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].OnPlan) continue;
                rects[i] = new Rectangle(m + (k % per2) * (sTile + Theme.S(4)), H - strip + Theme.S(20) + (k / per2) * (sTile + Theme.S(4)), sTile, sTile);
                k++;
            }
            return rects;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Rig == null) return;
            var list = Snapshot();
            bool plan = PlanMode(list);
            int rows = (list.Count + Cols - 1) / Cols;
            var min = plan ? Size.Empty : new Size(0, Gap + rows * (TileH + Gap) + Theme.S(8));
            if (AutoScrollMinSize != min) AutoScrollMinSize = min;
            var rects = TileLayout(list);
            if (plan && list.Any(f => !f.OnPlan))
            {
                int top = rects.Where((r, i) => !list[i].OnPlan).Min(r => r.Y) - Theme.S(20);
                using (var p = new Pen(Theme.Border)) g.DrawLine(p, Theme.S(8), top, ClientSize.Width - Theme.S(8), top);
                TextRenderer.DrawText(g, "Not on the stage plan", Font, new Point(Theme.S(8), top + 2), Theme.Dim);
            }
            if (list.Count == 0)
            {
                TextRenderer.DrawText(g, "No fixtures patched yet — open the Patch tab to add or import fixtures.", Font, ClientRectangle, Theme.Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            Dictionary<int, Dictionary<string, double>> outv;
            lock (Rig.Lock) outv = Rig.Out;
            var sel = new HashSet<int>(Rig.Selection);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var small = new Font(Font.FontFamily, 7.5f))
            using (var bold = new Font(Font, FontStyle.Bold))
                for (int i = 0; i < list.Count; i++)
                {
                    var f = list[i];
                    var r = rects[i];
                    if (!r.IntersectsWith(e.ClipRectangle)) continue;
                    Dictionary<string, double> v;
                    if (!outv.TryGetValue(f.Id, out v)) v = new Dictionary<string, double>();
                    bool isSel = sel.Contains(f.Id);
                    bool compact = r.Height < Theme.S(70);
                    using (var b = new SolidBrush(Theme.Tile)) g.FillRectangle(b, r);
                    using (var p = new Pen(isSel ? Color.FromArgb(220, 50, 50) : Theme.Border, isSel ? 3 : 1))
                        g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);

                    Color c = BeamColor(f, v);
                    int d = compact ? (int)(r.Width * 0.56) : Theme.S(36);
                    var circ = compact ? new Rectangle(r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2 + Theme.S(4), d, d)
                                       : new Rectangle(r.X + (r.Width - d) / 2, r.Y + Theme.S(18), d, d);
                    using (var b = new SolidBrush(c)) g.FillEllipse(b, circ);
                    using (var p = new Pen(Theme.Border)) g.DrawEllipse(p, circ);
                    if (compact)
                    {
                        TextRenderer.DrawText(g, f.Id.ToString(), small, new Point(r.X + 1, r.Y), f.T == null ? Color.Orange : Theme.Text);
                        if (Rig.InProg(f.Id)) using (var b = new SolidBrush(Color.FromArgb(255, 70, 70))) g.FillEllipse(b, r.Right - 8, r.Y + 3, 5, 5);
                        continue;
                    }

                    double pan, tilt;
                    if (f.T != null && (v.TryGetValue("Pan", out pan) | v.TryGetValue("Tilt", out tilt)))
                    {
                        v.TryGetValue("Pan", out pan); v.TryGetValue("Tilt", out tilt);
                        int bs = Theme.S(16);
                        var box = new Rectangle(r.Right - bs - 4, r.Y + 4, bs, bs);
                        using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, box);
                        g.FillEllipse(Brushes.White, box.X + (float)pan * bs - 2, box.Y + (float)tilt * bs - 2, 4, 4);
                    }
                    if (Rig.InProg(f.Id)) using (var b = new SolidBrush(Color.FromArgb(255, 70, 70))) g.FillEllipse(b, r.X + 5, r.Bottom - 12, 7, 7);
                    TextRenderer.DrawText(g, f.Id.ToString(), bold, new Point(r.X + 4, r.Y + 3), Theme.Text);
                    var nr = new Rectangle(r.X + 2, r.Bottom - Theme.S(20), r.Width - 4, Theme.S(18));
                    TextRenderer.DrawText(g, f.T == null ? "⚠ " + f.Name : f.Name, small, nr, f.T == null ? Color.Orange : Theme.Dim,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                }
            if (bandStart != null)
                using (var p = new Pen(Theme.Accent) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, band);
        }

        static Color BeamColor(Fixture f, Dictionary<string, double> v)
        {
            double r = 1, g = 1, b = 1, x;
            bool hasMix = false;
            if (v.ContainsKey("Red") || v.ContainsKey("Green") || v.ContainsKey("Blue"))
            {
                hasMix = true;
                r = Get(v, "Red"); g = Get(v, "Green"); b = Get(v, "Blue");
            }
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
            Func<double, int> k = q => (int)Math.Max(0, Math.Min(255, 18 + Math.Min(1, q) * dim * 237));
            return Color.FromArgb(k(r), k(g), k(b));
        }

        static double Get(Dictionary<string, double> v, string a) { double x; return v.TryGetValue(a, out x) ? x : 0; }

        int HitTest(Point p, List<Fixture> list)
        {
            var rects = TileLayout(list);
            for (int i = rects.Length - 1; i >= 0; i--) if (rects[i].Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Right && Rig != null)
            {
                var m = new ContextMenuStrip();
                var it = new ToolStripMenuItem("Stage plan layout (from ONYX)") { Checked = !GridLayout };
                it.Click += (s, a) => { GridLayout = false; Invalidate(); };
                var it2 = new ToolStripMenuItem("Grid layout") { Checked = GridLayout };
                it2.Click += (s, a) => { GridLayout = true; Invalidate(); };
                m.Items.Add(it); m.Items.Add(it2);
                m.Show(this, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left || Rig == null) return;
            var list = Snapshot();
            int hit = HitTest(e.Location, list);
            var sel = new List<int>(Rig.Selection);
            if (hit >= 0)
            {
                int id = list[hit].Id;
                if ((ModifierKeys & Keys.Control) != 0) { if (sel.Contains(id)) sel.Remove(id); else sel.Add(id); }
                else if ((ModifierKeys & Keys.Shift) != 0 && lastClicked >= 0)
                {
                    int a = list.FindIndex(f => f.Id == lastClicked);
                    if (a < 0) a = hit;
                    for (int i = Math.Min(a, hit); i <= Math.Max(a, hit); i++) if (!sel.Contains(list[i].Id)) sel.Add(list[i].Id);
                }
                else sel = new List<int> { id };
                lastClicked = id;
                if (SelectionChanged != null) SelectionChanged(sel);
            }
            else { bandStart = e.Location; band = new Rectangle(e.Location, Size.Empty); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (bandStart == null)
            {
                if (Rig == null) return;
                var list = Snapshot();
                int h = HitTest(e.Location, list);
                int id = h >= 0 ? list[h].Id : -1;
                if (id != tipFor) { tipFor = id; tip.SetToolTip(this, h >= 0 ? list[h].Id + "  " + list[h].Name + "\n" + list[h].Type + "\n" + list[h].Universe + "." + list[h].Address : ""); }
                return;
            }
            var s = bandStart.Value;
            band = Rectangle.FromLTRB(Math.Min(s.X, e.X), Math.Min(s.Y, e.Y), Math.Max(s.X, e.X), Math.Max(s.Y, e.Y));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (bandStart == null) return;
            bandStart = null;
            var list = Snapshot();
            var sel = (ModifierKeys & Keys.Control) != 0 ? new List<int>(Rig.Selection) : new List<int>();
            if (band.Width > 3 || band.Height > 3)
            {
                var rects = TileLayout(list);
                for (int i = 0; i < list.Count; i++) if (rects[i].IntersectsWith(band) && !sel.Contains(list[i].Id)) sel.Add(list[i].Id);
            }
            if (SelectionChanged != null) SelectionChanged(sel);
            Invalidate();
        }
    }
}
