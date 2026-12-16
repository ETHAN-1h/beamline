using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml;

namespace Beamline
{
    public class ImportRow
    {
        public int Id = -1;
        public string Name = "";
        public string Manufacturer = "", Model = "", Mode = "";
        public int Universe = -1, Address = -1, Channels = -1;
        public string TypeText
        {
            get
            {
                string s = (Manufacturer + " " + Model).Trim();
                if (Mode.Length > 0) s += " (" + Mode + ")";
                return s.Length > 0 ? s : "(unknown type)";
            }
        }
    }

    // Reads patch lists exported from Onyx, grandMA3/MA2 and most other consoles:
    // CSV / TSV / semicolon text with a header row, or XML.
    public static class PatchImporter
    {
        public static List<ImportRow> Parse(string path)
        {
            string text = File.ReadAllText(path);
            var trimmed = text.TrimStart('﻿', ' ', '\r', '\n', '\t');
            if (trimmed.StartsWith("<")) return ParseXml(text);
            return ParseTable(text);
        }

        // ---------- tables
        static readonly string[][] Keys = {
            new[] { "id", "fid", "fixture id", "fixtureid", "fixture #", "fixture no", "fixture number", "#", "no", "no.", "number", "num", "fixture" },
            new[] { "name", "label", "fixture name", "description", "user name" },
            new[] { "manufacturer", "make", "brand", "mfr", "vendor", "manufacturer name" },
            new[] { "model", "fixture type", "fixturetype", "type", "profile", "fixture model", "personality name", "device", "library" },
            new[] { "mode", "dmx mode", "personality", "dmxmode", "fixture mode" },
            new[] { "universe", "univ", "uni", "u", "line", "dmx line", "dmx universe", "port" },
            new[] { "address", "addr", "dmx", "dmx address", "start address", "patch", "start", "dmx channel", "start channel", "dmx start", "patch address" },
            new[] { "channels", "footprint", "channel count", "#ch", "ch", "chs", "dmx footprint", "num channels", "size" },
        };
        const int CId = 0, CName = 1, CMan = 2, CModel = 3, CMode = 4, CUni = 5, CAddr = 6, CCh = 7;

        static List<ImportRow> ParseTable(string text)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(l => l.Trim().Length > 0).ToList();
            var rows = new List<ImportRow>();
            if (lines.Count == 0) return rows;
            char delim = DetectDelimiter(lines.Take(10).ToList());

            int headerIdx = -1; int[] map = null;
            for (int i = 0; i < Math.Min(lines.Count, 30); i++)
            {
                var cells = Split(lines[i], delim);
                var m = MapHeader(cells);
                int found = m.Count(x => x >= 0);
                if (found >= 2 && (m[CAddr] >= 0 || m[CUni] >= 0) && (m[CModel] >= 0 || m[CId] >= 0 || m[CName] >= 0)) { headerIdx = i; map = m; break; }
            }
            if (map == null) throw new Exception("Couldn't find a header row (looking for columns like ID, Name, Type/Model, Mode, Universe, Address).");

            for (int i = headerIdx + 1; i < lines.Count; i++)
            {
                var c = Split(lines[i], delim);
                Func<int, string> get = k => map[k] >= 0 && map[k] < c.Count ? c[map[k]].Trim() : "";
                var r = new ImportRow();
                r.Id = ParseInt(get(CId));
                r.Name = get(CName);
                r.Manufacturer = get(CMan);
                r.Model = get(CModel);
                r.Mode = get(CMode);
                r.Channels = ParseInt(get(CCh));
                ParsePatch(get(CUni), get(CAddr), r);
                if (r.Address <= 0 && r.Model.Length == 0 && r.Name.Length == 0) continue;   // blank/subtotal line
                rows.Add(r);
            }
            return rows;
        }

        static char DetectDelimiter(List<string> sample)
        {
            char best = ','; int bestScore = -1;
            foreach (char d in new[] { '\t', ';', ',', '|' })
            {
                int score = sample.Sum(l => l.Count(ch => ch == d));
                if (score > bestScore) { best = d; bestScore = score; }
            }
            return best;
        }

        static List<string> Split(string line, char d)
        {
            var l = new List<string>();
            var sb = new System.Text.StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') { if (q && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = !q; }
                else if (c == d && !q) { l.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            l.Add(sb.ToString());
            return l;
        }

        static int[] MapHeader(List<string> cells)
        {
            var m = Enumerable.Repeat(-1, Keys.Length).ToArray();
            var norm = cells.Select(c => Regex.Replace(c.Trim().Trim('"').ToLowerInvariant(), @"\s+", " ")).ToList();
            // exact matches first, then "contains" matches
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k < Keys.Length; k++)
                {
                    if (m[k] >= 0) continue;
                    for (int i = 0; i < norm.Count; i++)
                    {
                        if (m.Contains(i)) continue;
                        bool hit = pass == 0 ? Keys[k].Contains(norm[i]) : Keys[k].Any(key => key.Length > 3 && norm[i].Contains(key));
                        if (hit) { m[k] = i; break; }
                    }
                }
            return m;
        }

        static int ParseInt(string s)
        {
            var m = Regex.Match(s ?? "", @"\d+");
            int v;
            return m.Success && int.TryParse(m.Value, out v) ? v : -1;
        }

        // Accepts "5.001", "5/1", "5:1", "5-1", "U5 A1", absolute addresses (e.g. 2561 = 6.1) or separate columns
        static void ParsePatch(string uniText, string addrText, ImportRow r)
        {
            var m = Regex.Match(addrText ?? "", @"(\d+)\s*[\.:/\-]\s*(\d+)");
            if (m.Success) { r.Universe = int.Parse(m.Groups[1].Value); r.Address = int.Parse(m.Groups[2].Value); return; }
            int a = ParseInt(addrText), u = ParseInt(uniText);
            if (a > 512 && u < 0) { r.Universe = (a - 1) / 512 + 1; r.Address = (a - 1) % 512 + 1; return; }
            var um = Regex.Match(uniText ?? "", @"(\d+)\s*[\.:/\-]\s*(\d+)");
            if (um.Success && a < 0) { r.Universe = int.Parse(um.Groups[1].Value); r.Address = int.Parse(um.Groups[2].Value); return; }
            r.Universe = u; r.Address = a;
        }

        // ---------- XML (grandMA3 / MA2 / generic)
        static List<ImportRow> ParseXml(string text)
        {
            var doc = new XmlDocument();
            doc.LoadXml(text);
            var onyx = ParseOnyx(doc);
            if (onyx != null) return onyx;
            var rows = new List<ImportRow>();
            foreach (XmlElement e in doc.GetElementsByTagName("*"))
            {
                var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (XmlAttribute a in e.Attributes) attrs[a.Name] = a.Value;
                // MA2 style: <Patch><Address>..</Address></Patch> children
                foreach (XmlNode ch in e.ChildNodes)
                {
                    var ce = ch as XmlElement;
                    if (ce == null) continue;
                    if (!ce.HasChildNodes || ce.ChildNodes.Count == 1 && ce.FirstChild is XmlText)
                        if (!attrs.ContainsKey(ce.Name)) attrs[ce.Name] = ce.InnerText;
                    if (ce.Name.Equals("Patch", StringComparison.OrdinalIgnoreCase))
                        foreach (XmlNode pc in ce.ChildNodes)
                            if (pc is XmlElement && pc.Name.Equals("Address", StringComparison.OrdinalIgnoreCase) && !attrs.ContainsKey("Patch")) attrs["Patch"] = pc.InnerText;
                }
                string patch = First(attrs, "Patch", "Address", "DMX", "DMXAddress", "Addr", "StartAddress");
                if (patch == null) continue;
                string id = First(attrs, "FID", "FixtureID", "Fixture_ID", "ID", "No", "Index", "CID");
                string type = First(attrs, "FixtureType", "Fixture_Type", "Type", "Model", "Profile", "Library");
                if (id == null && type == null) continue;
                var r = new ImportRow();
                r.Id = ParseInt(id);
                r.Name = First(attrs, "Name", "Label") ?? "";
                r.Manufacturer = First(attrs, "Manufacturer", "Make") ?? "";
                r.Model = type ?? "";
                r.Mode = First(attrs, "Mode", "DMXMode", "DMX_Mode") ?? "";
                r.Channels = ParseInt(First(attrs, "Channels", "Footprint", "ChannelCount"));
                ParsePatch(First(attrs, "Universe", "Line"), patch, r);
                if (r.Address > 0) rows.Add(r);
            }
            return rows;
        }

        // ONYX "Export Patch" report (<ShowName>.Fixture.ONYX.xml):
        // <Fixtures><Fixture nr="10" name="FOH 1" manufacturer="VANGAA" model="VG-PB200W-C" cntChannels="5"
        //   moniker="...:VANGAA/VG-PB200W-C/<mode>.xml"><DMXChannel universe="3" startAddress="10"/></Fixture>
        static List<ImportRow> ParseOnyx(XmlDocument doc)
        {
            var root = doc.DocumentElement;
            if (root == null || root.Name != "Fixtures") return null;
            var fixtures = root.SelectNodes("Fixture");
            if (fixtures.Count == 0) return null;
            var rows = new List<ImportRow>();
            foreach (XmlElement f in fixtures)
            {
                var dmx = f.SelectSingleNode("DMXChannel") as XmlElement;
                if (dmx == null) continue;                        // virtual Onyx items (zones, processors) have no DMX
                var r = new ImportRow();
                r.Id = ParseInt(f.GetAttribute("nr"));
                r.Manufacturer = f.GetAttribute("manufacturer").Trim();
                r.Model = f.GetAttribute("model").Trim();
                r.Channels = ParseInt(f.GetAttribute("cntChannels"));
                // mode = last part of the library moniker, minus ".xml" and any "?option"
                string mon = f.GetAttribute("moniker");
                string mode = mon.Contains("/") ? mon.Substring(mon.LastIndexOf('/') + 1) : "";
                int q = mode.IndexOf('?'); if (q >= 0) mode = mode.Substring(0, q);
                if (mode.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) mode = mode.Substring(0, mode.Length - 4);
                if (mode.Equals(r.Model, StringComparison.OrdinalIgnoreCase)) mode = "";
                r.Mode = mode.Trim();
                string name = f.GetAttribute("name").Trim();
                if (name.Length == 0 || name == "Main" || name == "Fixture")
                    name = (f.GetAttribute("displayName").Trim().Length > 0 ? f.GetAttribute("displayName").Trim() : r.Model) + " " + r.Id;
                r.Name = name;
                r.Universe = ParseInt(dmx.GetAttribute("universe"));
                r.Address = ParseInt(dmx.GetAttribute("startAddress"));
                if (r.Address > 0) rows.Add(r);
            }
            return rows;
        }

        static string First(Dictionary<string, string> d, params string[] keys)
        {
            string v;
            foreach (var k in keys) if (d.TryGetValue(k, out v) && v.Trim().Length > 0) return v.Trim();
            return null;
        }

        // ---------- type guessing
        public static FixtureType Guess(ImportRow r)
        {
            string s = (r.TypeText + " " + r.Name).ToLowerInvariant();
            var exact = Library.All.FirstOrDefault(t => t.Key.ToLowerInvariant() == r.TypeText.ToLowerInvariant()
                                                     || (t.Name.ToLowerInvariant() == r.Model.ToLowerInvariant() && t.Mode.ToLowerInvariant() == r.Mode.ToLowerInvariant()));
            if (exact != null) return exact;

            string family;
            bool small = r.Channels > 0 && r.Channels <= 8;   // small colour fixtures, not movers
            if (small && Has(s, "rgbaw", "rgbawuv", "rgbwauv", "hex", "6in1", "6-in-1")) family = "RGBAW+UV Par";
            else if (small && Has(s, "rgbw", "quad", "4in1", "4-in-1")) family = "RGBW Par";
            else if (small && Has(s, "washer", "strip", "bar", "batten")) family = r.Channels == 4 ? "RGBW Par" : "LED Bar RGB";
            else if (Has(s, "spot", "profile")) family = "Moving Head Spot";
            else if (Has(s, "beam", "sharpy")) family = "Moving Head Beam";
            else if (Has(s, "wash", "aura", "zoom")) family = "Moving Head Wash";
            else if (Has(s, "strobe", "atomic", "jdc")) family = "Strobe";
            else if (Has(s, "blinder", "molefay", "audience")) family = "Blinder";
            else if (Has(s, "fog", "haze", "hazer", "smoke")) family = "Fog / Haze";
            else if (Has(s, "rgbaw", "rgbawuv", "rgbwauv", "hex", "6in1", "6-in-1")) family = "RGBAW+UV Par";
            else if (Has(s, "rgbw", "quad", "4in1", "4-in-1")) family = "RGBW Par";
            else if (Has(s, "bar", "batten", "strip", "washer")) family = r.Channels == 4 ? "RGBW Par" : "LED Bar RGB";
            else if (Has(s, "rgb", "par", "led")) family = "RGB Par";
            else if (Has(s, "dimmer", "conventional", "source four", "s4", "fresnel", "ellipsoidal", "leko", "pc ", "generic")) family = "Dimmer";
            else family = r.Channels == 1 ? "Dimmer" : null;

            var cands = Library.All.Where(t => family != null && t.Name == family).ToList();
            if (cands.Count == 0) return null;
            if (r.Channels > 0)
            {
                var m = cands.FirstOrDefault(t => t.Footprint == r.Channels);
                if (m != null) return m;
                int modeCh = ParseInt(r.Mode);
                m = cands.FirstOrDefault(t => t.Footprint == modeCh);
                if (m != null) return m;
                return null;   // family known but footprint differs: better to make a placeholder
            }
            int mc = ParseInt(r.Mode);
            return cands.FirstOrDefault(t => t.Footprint == mc) ?? cands[0];
        }

        static bool Has(string s, params string[] words) { return words.Any(w => s.Contains(w)); }

        // Placeholder for fixtures we can't identify: N generic channels, editable later in Fixture types…
        public static FixtureType Placeholder(ImportRow r)
        {
            var t = new FixtureType();
            t.Manufacturer = r.Manufacturer.Length > 0 ? r.Manufacturer : "Imported";
            t.Name = r.Model.Length > 0 ? r.Model : "Unknown fixture";
            t.Mode = r.Mode.Length > 0 ? r.Mode : (r.Channels > 0 ? r.Channels + "ch" : "");
            int n = Math.Max(1, r.Channels);
            for (int i = 0; i < n; i++) t.Channels.Add(new ChannelDef { Attr = i == 0 ? "Dimmer" : "Generic" });
            return t;
        }
    }

    public partial class MainForm
    {
        public static string[] RenamedType;   // set by the type editor: { oldKey, newKey }

        public void OnTypesChanged()
        {
            if (RenamedType != null)
            {
                lock (rig.Lock) foreach (var f in rig.Fixtures) if (f.Type == RenamedType[0]) f.Type = RenamedType[1];
                RenamedType = null;
            }
            RefreshPatchList();
            RebuildFamily();
        }

        void ImportPatch()
        {
            string path;
            using (var d = new OpenFileDialog())
            {
                d.Title = "Import patch list (Onyx / grandMA3 / MA2 / CSV)";
                d.Filter = "Patch exports|*.csv;*.txt;*.tsv;*.xml|All files|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.FileName;
            }
            List<ImportRow> rows;
            try { rows = PatchImporter.Parse(path); }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't read that file:\n" + ex.Message, "Import"); return; }
            if (rows.Count == 0) { MessageBox.Show(this, "No fixtures found in that file.", "Import"); return; }

            // one mapping row per distinct fixture type
            var distinct = rows.GroupBy(r => r.TypeText).Select(g => g.First()).ToList();
            var lib = Library.All.OrderBy(t => t.Key).ToList();
            const string Placeholder = "➕ Create placeholder type (edit it later)";
            var choices = new List<string> { Placeholder };
            choices.AddRange(lib.Select(t => t.Key + "  · " + t.Footprint + "ch"));

            using (var d = new DialogForm("Import " + rows.Count + " fixtures from " + Path.GetFileName(path)))
            {
                var grid = new DataGridView();
                grid.Size = new Size(S(820), S(Math.Min(420, 60 + distinct.Count * 26)));
                grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.RowHeadersVisible = false;
                grid.BackgroundColor = Theme.Input; grid.GridColor = Theme.Border; grid.BorderStyle = BorderStyle.None;
                grid.EnableHeadersVisualStyles = false;
                grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Button; grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Text;
                grid.DefaultCellStyle.BackColor = Theme.Input; grid.DefaultCellStyle.ForeColor = Theme.Text;
                var cSrc = new DataGridViewTextBoxColumn(); cSrc.HeaderText = "Type in file"; cSrc.ReadOnly = true; cSrc.Width = S(300);
                var cN = new DataGridViewTextBoxColumn(); cN.HeaderText = "Qty"; cN.ReadOnly = true; cN.Width = S(45);
                var cMap = new DataGridViewComboBoxColumn(); cMap.HeaderText = "Use Beamline type"; cMap.Width = S(450);
                cMap.FlatStyle = FlatStyle.Flat; cMap.Items.AddRange(choices.ToArray());
                grid.Columns.AddRange(new DataGridViewColumn[] { cSrc, cN, cMap });
                foreach (var r in distinct)
                {
                    var g = PatchImporter.Guess(r);
                    int qty = rows.Count(x => x.TypeText == r.TypeText);
                    string ch = r.Channels > 0 ? "  [" + r.Channels + "ch]" : "";
                    grid.Rows.Add(r.TypeText + ch, qty, g == null ? Placeholder : g.Key + "  · " + g.Footprint + "ch");
                }
                d.AddRow("", new Label { Text = "Check how each fixture type maps. Unknown fixtures get a placeholder you can define under Fixture types….", AutoSize = true, ForeColor = Theme.Dim, MaximumSize = new Size(S(820), 0) });
                d.AddRow("Types", grid);
                var chkReplace = Chk("Replace the current patch (otherwise add to it)"); chkReplace.Checked = rig.Fixtures.Count == 0;
                var chkGroups = Chk("Make a group for each fixture type"); chkGroups.Checked = true;
                d.AddRow("", chkReplace);
                d.AddRow("", chkGroups);
                var p = engine.Patch;
                if (p.MatrixEnabled && !p.MatrixDdp)
                {
                    int last = p.StartUniverse + p.UniverseCount - 1;
                    if (rows.Any(r => r.Universe >= p.StartUniverse && r.Universe <= last))
                        d.AddRow("", new Label
                        {
                            Text = "⚠ Some fixtures are on universes " + p.StartUniverse + "–" + last + ", which your LED matrix also uses. " +
                                   "Move the matrix (Setup tab) or turn it off if they clash.",
                            AutoSize = true, ForeColor = Color.FromArgb(255, 170, 60), MaximumSize = new Size(S(820), 0)
                        });
                }
                if (d.ShowDialog(this) != DialogResult.OK) return;
                grid.EndEdit();

                var typeFor = new Dictionary<string, FixtureType>();
                for (int i = 0; i < distinct.Count; i++)
                {
                    string choice = Convert.ToString(grid.Rows[i].Cells[2].Value);
                    FixtureType t;
                    if (choice == Placeholder || string.IsNullOrEmpty(choice))
                    {
                        t = PatchImporter.Placeholder(distinct[i]);
                        var existing = Library.Find(t.Key);
                        if (existing != null) t = existing; else Library.AddOrReplace(t);
                    }
                    else t = lib[choices.IndexOf(choice) - 1];
                    typeFor[distinct[i].TypeText] = t;
                }

                var added = new List<Fixture>();
                lock (rig.Lock)
                {
                    if (chkReplace.Checked) { rig.Fixtures.Clear(); rig.Prog.Clear(); rig.ProgFx.Clear(); }
                    var used = new HashSet<int>(rig.Fixtures.Select(f => f.Id));
                    int next = used.Count == 0 ? 1 : used.Max() + 1;
                    foreach (var r in rows)
                    {
                        var t = typeFor[r.TypeText];
                        int id = r.Id > 0 && !used.Contains(r.Id) ? r.Id : next;
                        while (used.Contains(id)) id++;
                        used.Add(id); next = Math.Max(next, id + 1);
                        var f = new Fixture();
                        f.Id = id; f.Type = t.Key; f.T = t;
                        f.Name = r.Name.Length > 0 ? r.Name : (r.Model.Length > 0 ? r.Model : t.Name) + " " + id;
                        f.Universe = r.Universe > 0 ? r.Universe : 1;
                        f.Address = r.Address > 0 ? r.Address : 1;
                        rig.Fixtures.Add(f); added.Add(f);
                    }
                }
                if (chkReplace.Checked) { groups.Clear(); rig.Selection = new List<int>(); }
                if (chkGroups.Checked)
                    foreach (var g in added.GroupBy(f => f.T.Name + (f.T.Mode.Length > 0 ? " " + f.T.Mode : "")))
                        groups.Add(new Group { Name = g.Key, Ids = g.Select(f => f.Id).ToList() });
                RebuildGroups();
                RefreshPatchList();
                int ph = added.Count(f => f.T.Channels.All(c => c.Attr == "Dimmer" || c.Attr == "Generic") && f.T.Channels.Count > 1);
                MessageBox.Show(this, "Imported " + added.Count + " fixtures." +
                    (ph > 0 ? "\n\n" + ph + " use placeholder types — open Patch ▸ Fixture types… to give their channels real attributes." : ""), "Import");
            }
        }
    }
}
