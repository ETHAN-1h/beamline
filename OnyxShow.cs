using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace LumaGrid
{
    // ---------------------------------------------------------------- ONYX show (.OnyxShow) import
    // An .OnyxShow file is a SQL Server database backup (zipped in newer builds). We restore it into a
    // private SQL Server LocalDB instance (LocalDB is installed with ONYX), read the tables, then drop it.

    public class OnyxCueList
    {
        public int Id;
        public string Name = "";
        public bool OnPlayback;
        public List<Cue> Cues = new List<Cue>();
        public override string ToString() { return Name + "   (" + Cues.Count + (Cues.Count == 1 ? " cue)" : " cues)"); }
    }

    public class OnyxShowData
    {
        public string Name = "";
        public List<FixtureType> Types = new List<FixtureType>();
        public List<Fixture> Fixtures = new List<Fixture>();
        public List<Group> Groups = new List<Group>();
        public List<OnyxCueList> CueLists = new List<OnyxCueList>();
        public int PlanCount;
        public int SkippedFx;

        // lists ticked by default: on a playback button, or a real cue stack (3+ cues)
        public bool DefaultPick(OnyxCueList l) { return l.Cues.Count > 0 && (l.OnPlayback || l.Cues.Count >= 3); }

        public ShowFile ToShow(IEnumerable<OnyxCueList> lists, ShowFile basis)
        {
            var s = new ShowFile();
            if (basis != null) { s.Patch = basis.Patch; s.Layers = basis.Layers; s.Master = basis.Master; s.FfmpegPath = basis.FfmpegPath; }
            s.Fixtures = Fixtures.Select(f => f.Clone()).ToList();
            s.Types = Types.ToList();
            s.Groups = Groups.ToList();
            foreach (var l in lists)
                for (int i = 0; i < l.Cues.Count; i++)
                {
                    var c = l.Cues[i];
                    c.List = l.Name; c.Block = i == 0;
                    s.Cues.Add(c);
                }
            return s;
        }

        // move the LED matrix past the fixtures' universes if they overlap
        public static bool MoveMatrixClear(PatchSettings p, IEnumerable<Fixture> fixtures)
        {
            if (p == null || !p.MatrixEnabled || p.MatrixDdp || !fixtures.Any()) return false;
            int last = p.StartUniverse + p.UniverseCount - 1;
            if (!fixtures.Any(f => f.Universe >= p.StartUniverse && f.Universe <= last)) return false;
            p.StartUniverse = fixtures.Max(f => f.Universe) + 1;
            return true;
        }
    }

    public static class OnyxShowReader
    {
        const string Instance = "LumaGridImport";

        public static OnyxShowData Read(string path, Action<string> progress)
        {
            if (progress == null) progress = s => { };
            string tmp = Path.Combine(Path.GetTempPath(), "LumaGridOnyx", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            string bak = Path.Combine(tmp, "show.bak");
            string db = "LGOnyx_" + Guid.NewGuid().ToString("N");
            string master = "Server=(localdb)\\" + Instance + ";Integrated Security=true;Connect Timeout=90;Pooling=false";
            bool restored = false;
            try
            {
                progress("Unpacking show file…");
                var head = new byte[4];
                using (var f = File.OpenRead(path)) f.Read(head, 0, 4);
                if (head[0] == 'P' && head[1] == 'K')
                {
                    using (var z = ZipFile.OpenRead(path))
                    {
                        var e = z.Entries.OrderByDescending(x => x.Length).FirstOrDefault();
                        if (e == null) throw new Exception("The show file is empty.");
                        e.ExtractToFile(bak, true);
                    }
                }
                else if (head[0] == 'T' && head[1] == 'A' && head[2] == 'P' && head[3] == 'E') File.Copy(path, bak, true);
                else throw new Exception("This doesn't look like an ONYX show file.");

                progress("Starting SQL Server LocalDB…");
                StartLocalDb();

                progress("Opening the ONYX database (this can take a minute)…");
                var files = Query(master, "RESTORE FILELISTONLY FROM DISK = N'" + Esc(bak) + "'", 300);
                var moves = new List<string>();
                foreach (DataRow r in files.Rows)
                {
                    string ln = Convert.ToString(r["LogicalName"]);
                    string ext = Convert.ToString(r["Type"]) == "L" ? ".ldf" : ".mdf";
                    moves.Add("MOVE N'" + Esc(ln) + "' TO N'" + Esc(Path.Combine(tmp, db + "_" + moves.Count + ext)) + "'");
                }
                Exec(master, "RESTORE DATABASE [" + db + "] FROM DISK = N'" + Esc(bak) + "' WITH " + string.Join(", ", moves.ToArray()) + ", REPLACE", 900);
                restored = true;

                progress("Reading fixtures, groups and cues…");
                string cs = "Server=(localdb)\\" + Instance + ";Database=" + db + ";Integrated Security=true;Connect Timeout=90;Pooling=false";
                var data = Build(cs);
                data.Name = ShowName(path);
                return data;
            }
            finally
            {
                if (restored)
                    try { Exec(master, "ALTER DATABASE [" + db + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + db + "]", 120); } catch { }
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        static string ShowName(string path)
        {
            string n = Path.GetFileNameWithoutExtension(path);
            int b = n.IndexOf("_Build_", StringComparison.OrdinalIgnoreCase);
            if (b > 0) n = n.Substring(0, b);
            // strip the "_2026-11-09_2210" save stamp
            var m = System.Text.RegularExpressions.Regex.Match(n, @"^(.*)_\d{4}-\d{2}-\d{2}_\d{4}$");
            if (m.Success) n = m.Groups[1].Value;
            return n.Trim();
        }

        static string Esc(string s) { return s.Replace("'", "''"); }

        public static string FindLocalDb()
        {
            var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"C:\Program Files" };
            foreach (var root in roots.Distinct())
            {
                string dir = Path.Combine(root, "Microsoft SQL Server");
                if (!Directory.Exists(dir)) continue;
                var best = Directory.GetDirectories(dir)
                    .Select(d => new { d, n = Num(Path.GetFileName(d)) })
                    .Where(x => x.n > 0 && File.Exists(Path.Combine(x.d, @"Tools\Binn\SqlLocalDB.exe")))
                    .OrderByDescending(x => x.n).FirstOrDefault();
                if (best != null) return Path.Combine(best.d, @"Tools\Binn\SqlLocalDB.exe");
            }
            return null;
        }

        static int Num(string s) { int n; return int.TryParse(s, out n) ? n : 0; }

        static void StartLocalDb()
        {
            string exe = FindLocalDb();
            if (exe == null)
                throw new Exception("Reading ONYX shows needs Microsoft SQL Server LocalDB, which ONYX installs. " +
                                    "Run this on a PC with ONYX installed, or install \"SQL Server Express LocalDB\".");
            Run(exe, "create " + Instance);   // fails harmlessly if it exists
            Run(exe, "start " + Instance);
        }

        static void Run(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(60000); }
        }

        static DataTable Query(string cs, string sql, int timeout)
        {
            using (var cn = new SqlConnection(cs))
            {
                cn.Open();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandText = sql; cmd.CommandTimeout = timeout;
                    var t = new DataTable();
                    using (var r = cmd.ExecuteReader()) t.Load(r);
                    return t;
                }
            }
        }

        static void Exec(string cs, string sql, int timeout)
        {
            using (var cn = new SqlConnection(cs))
            {
                cn.Open();
                using (var cmd = cn.CreateCommand()) { cmd.CommandText = sql; cmd.CommandTimeout = timeout; cmd.ExecuteNonQuery(); }
            }
        }

        static string S(DataRow r, string c) { object o = r[c]; return o == null || o is DBNull ? "" : System.Convert.ToString(o).Trim(); }
        static int I(DataRow r, string c, int def)
        {
            object o = r[c];
            if (o == null || o is DBNull) return def;
            int v; double d;
            if (int.TryParse(System.Convert.ToString(o), out v)) return v;
            if (double.TryParse(System.Convert.ToString(o), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out d)) return (int)d;
            return def;
        }
        static double D(DataRow r, string c)
        {
            object o = r[c];
            if (o == null || o is DBNull) return 0;
            try { return System.Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture); } catch { return 0; }
        }
        static string G(DataRow r, string c) { return S(r, c).ToLowerInvariant(); }   // guid key

        // ONYX parameter path (e.g. "Source/Color/Red", "Head/Pan") -> LumaGrid attribute
        public static string MapAttr(string path, string chName)
        {
            string p = (path ?? "").ToLowerInvariant().Replace(" ", "");
            string n = (chName ?? "").ToLowerInvariant().Replace(" ", "");
            if (p.Length == 0) p = n;
            if (p.Contains("speed") && !p.StartsWith("source/dimmer")) return "Speed";
            if (p.Contains("strobe") || p.Contains("shutter")) return "Shutter";
            if (p.StartsWith("source/dimmer") || p == "intensity" || p == "dimmer") return "Dimmer";
            if (p.StartsWith("head/pan") || p == "pan") return "Pan";
            if (p.StartsWith("head/tilt") || p == "tilt") return "Tilt";
            if (p.StartsWith("source/color") || p.StartsWith("color"))
            {
                string last = p.Substring(p.LastIndexOf('/') + 1);
                switch (last)
                {
                    case "red": return "Red";
                    case "green": return "Green";
                    case "blue": return "Blue";
                    case "white": return "White";
                    case "amber": return "Amber";
                    case "uv": return "UV";
                    case "lime": return "Lime";
                    case "coolwhite": return "CoolWhite";
                    case "warmwhite": return "WarmWhite";
                    case "cyan": return "Cyan";
                    case "magenta": return "Magenta";
                    case "yellow": return "Yellow";
                    case "cto": case "ctc": case "ctb": case "colortemperature": return "CTO";
                }
                if (p.Contains("wheel") || p == "source/color" || p.Contains("macro") || p.Contains("scroll")) return "ColorWheel";
                return "Generic";
            }
            if (p.Contains("gobo")) return p.Contains("rot") || p.Contains("index") ? "GoboRotate" : "Gobo";
            if (p.Contains("prism")) return "Prism";
            if (p.Contains("zoom")) return "Zoom";
            if (p.Contains("focus")) return "Focus";
            if (p.Contains("iris")) return "Iris";
            if (p.Contains("frost")) return "Frost";
            if (p.StartsWith("control")) return "Control";
            return "Generic";
        }

        static int Rank(string attr) { return attr == "Generic" ? 0 : attr == "Control" ? 1 : 2; }

        static readonly HashSet<string> GenericNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "", "output", "angle", "frequency", "selection", "level", "command", "function", "position", "functionalityname", "nofunction", "rotation", "speed" };

        class ChanInfo { public string Attr; public bool Low; public bool Virtual; }

        static OnyxShowData Build(string cs)
        {
            var data = new OnyxShowData();

            // ---- fixture types
            var typeRows = Query(cs, "SELECT id, manufacturer, model, mode, d_nrChannels FROM FixtureType", 120);
            var chRows = Query(cs, "SELECT c.idFixtureType, c.number, c.name, c.defaultValue, c.idFixtureTypeChannel, p.path, p.name AS pname " +
                                   "FROM FixtureTypeInfo_Channel c LEFT JOIN FixtureTypeParameter p ON p.id = c.idFixtureTypeParameter", 300);
            var resRows = Query(cs, "SELECT idFixtureTypeChannel, resolution, bitShiftLeft FROM FixtureTypeChannel_Resolution", 120);
            var rngRows = Query(cs, "SELECT r.idFixtureTypeChannel, r.firstValue, r.lastValue, p.name AS pname, p.label " +
                                    "FROM FixtureTypeInfo_Range r JOIN FixtureTypeParameter p ON p.id = r.idFixtureTypeParameter", 300);

            var lowChan = new HashSet<string>();
            foreach (DataRow r in resRows.Rows) if (I(r, "resolution", 8) == 16 && I(r, "bitShiftLeft", 8) == 0) lowChan.Add(G(r, "idFixtureTypeChannel"));

            var ranges = new Dictionary<string, List<ChannelRange>>();
            foreach (DataRow r in rngRows.Rows)
            {
                string name = S(r, "label"); if (name.Length == 0) name = S(r, "pname");
                if (GenericNames.Contains(name.Replace(" ", ""))) continue;
                int a = I(r, "firstValue", 0), b = I(r, "lastValue", 255);
                if (b > 255) { a >>= 8; b >>= 8; }
                a = Math.Max(0, Math.Min(255, a)); b = Math.Max(a, Math.Min(255, b));
                string k = G(r, "idFixtureTypeChannel");
                List<ChannelRange> l;
                if (!ranges.TryGetValue(k, out l)) { l = new List<ChannelRange>(); ranges[k] = l; }
                if (l.Count < 48 && !l.Any(x => x.Name == name && x.From == a)) l.Add(new ChannelRange(name, a, b));
            }

            var chanInfo = new Dictionary<string, ChanInfo>();          // type channel -> attribute (also virtual channels)
            var chByType = chRows.Rows.Cast<DataRow>().GroupBy(r => G(r, "idFixtureType")).ToDictionary(g => g.Key, g => g.ToList());
            var typeByChan = new Dictionary<string, string>();
            foreach (DataRow r in chRows.Rows) typeByChan[G(r, "idFixtureTypeChannel")] = G(r, "idFixtureType");

            var builtTypes = new Dictionary<string, FixtureType>();     // onyx type id -> type
            foreach (DataRow tr in typeRows.Rows)
            {
                string tid = G(tr, "id");
                List<DataRow> rows;
                if (!chByType.TryGetValue(tid, out rows)) continue;
                var t = new FixtureType();
                t.Manufacturer = S(tr, "manufacturer"); if (t.Manufacturer.Length == 0) t.Manufacturer = "ONYX";
                t.Name = S(tr, "model"); t.Mode = S(tr, "mode");
                if (t.Mode == t.Name) t.Mode = "";
                int nCh = Math.Max(I(tr, "d_nrChannels", 0), rows.Max(r => I(r, "number", 0)));

                // virtual channels (no DMX number, e.g. virtual intensity)
                foreach (var r in rows.Where(r => I(r, "number", 0) <= 0))
                {
                    string k = G(r, "idFixtureTypeChannel");
                    string at = MapAttr(S(r, "path"), S(r, "name"));
                    ChanInfo ci;
                    if (!chanInfo.TryGetValue(k, out ci) || Rank(at) > Rank(ci.Attr)) chanInfo[k] = new ChanInfo { Attr = at, Virtual = true };
                }
                for (int n = 1; n <= nCh; n++)
                {
                    var rs = rows.Where(r => I(r, "number", 0) == n).ToList();
                    var c = new ChannelDef();
                    if (rs.Count > 0)
                    {
                        string best = "Generic";
                        foreach (var r in rs) { string at = MapAttr(S(r, "path"), S(r, "name")); if (Rank(at) > Rank(best)) best = at; }
                        if (best == "Generic") best = MapAttr(S(rs[0], "name"), null);
                        string k = G(rs[0], "idFixtureTypeChannel");
                        c.Attr = best;
                        if (best == "Generic" && S(rs[0], "name").ToLowerInvariant().Contains("relay")) best = "Dimmer";
                        c.Attr = best;
                        c.Low = lowChan.Contains(k) && best != "Generic" && best != "Control";
                        // custom profiles often list Pan, Tilt, Pan, Tilt: the second of each is the fine channel
                        if (!c.Low && (best == "Pan" || best == "Tilt") && t.Channels.Any(o => o.Attr == best && !o.Low)) c.Low = true;
                        int def = rs.Select(r => I(r, "defaultValue", -1)).Where(v => v >= 0).DefaultIfEmpty(0).First();
                        if (def > 255) def >>= 8;
                        c.Default = Math.Max(0, Math.Min(255, def));
                        List<ChannelRange> rl;
                        if (!c.Low && ranges.TryGetValue(k, out rl) && !(rl.Count == 1 && rl[0].From == 0 && rl[0].To == 255))
                            c.Ranges = rl.OrderBy(x => x.From).ToList();
                        foreach (var r in rs) chanInfo[G(r, "idFixtureTypeChannel")] = new ChanInfo { Attr = c.Attr, Low = c.Low };
                    }
                    t.Channels.Add(c);
                }
                // a fine channel needs its coarse partner; otherwise it's just an 8-bit channel
                foreach (var c in t.Channels) if (c.Low && !t.Channels.Any(o => o != c && !o.Low && o.Attr == c.Attr)) c.Low = false;
                // pan/tilt rest at centre
                foreach (var c in t.Channels) if ((c.Attr == "Pan" || c.Attr == "Tilt") && c.Default == 0) c.Default = c.Low ? 0 : 128;
                builtTypes[tid] = t;
            }

            // ---- fixtures (top level), their parts, and DMX patch
            var fixRows = Query(cs, "SELECT id, idSuperPart, fixtureNr, name FROM Fixture", 120);
            var topOf = new Dictionary<string, string>();
            var nrOf = new Dictionary<string, int>();
            var nameOf = new Dictionary<string, string>();
            foreach (DataRow r in fixRows.Rows)
            {
                string id = G(r, "id"), sup = G(r, "idSuperPart");
                topOf[id] = sup.Length > 0 ? sup : id;
                nrOf[id] = I(r, "fixtureNr", 0);
                nameOf[id] = S(r, "name");
            }
            // walk up nested parts
            foreach (var k in topOf.Keys.ToList()) { string t = topOf[k]; int guard = 0; while (topOf.ContainsKey(t) && topOf[t] != t && guard++ < 8) t = topOf[t]; topOf[k] = t; }

            var lcRows = Query(cs, "SELECT address, idFixture, idFixtureTypeChannel, d_resolution FROM LogicalChannel", 120);
            var dmxRows = Query(cs, "SELECT universe, address, idAssignedFixture FROM DMXChannel WHERE idAssignedFixture IS NOT NULL", 120);

            var typeVotes = new Dictionary<string, Dictionary<string, int>>();
            foreach (DataRow r in lcRows.Rows)
            {
                string fid = G(r, "idFixture"), tid;
                if (!topOf.ContainsKey(fid) || !typeByChan.TryGetValue(G(r, "idFixtureTypeChannel"), out tid)) continue;
                string top = topOf[fid];
                Dictionary<string, int> v;
                if (!typeVotes.TryGetValue(top, out v)) { v = new Dictionary<string, int>(); typeVotes[top] = v; }
                int c; v.TryGetValue(tid, out c); v[tid] = c + 1;
            }
            var patch = new Dictionary<string, int[]>();   // top -> {universe, address}
            foreach (DataRow r in dmxRows.Rows)
            {
                string fid = G(r, "idAssignedFixture");
                if (!topOf.ContainsKey(fid)) continue;
                string top = topOf[fid];
                int u = I(r, "universe", 0), a = I(r, "address", 0);
                if (u <= 0 || a <= 0) continue;
                int[] cur;
                if (!patch.TryGetValue(top, out cur) || u * 1000 + a < cur[0] * 1000 + cur[1]) patch[top] = new[] { u, a };
            }

            var fixtureIdOf = new Dictionary<string, int>();   // top guid -> LumaGrid id
            var usedIds = new HashSet<int>();
            var usedTypes = new HashSet<FixtureType>();
            foreach (var kv in patch.OrderBy(k => nrOf[k.Key]))
            {
                string top = kv.Key;
                Dictionary<string, int> votes;
                if (!typeVotes.TryGetValue(top, out votes)) continue;
                string tid = votes.OrderByDescending(v => builtTypes.ContainsKey(v.Key) ? builtTypes[v.Key].Channels.Count : 0).ThenByDescending(v => v.Value).First().Key;
                FixtureType t;
                if (!builtTypes.TryGetValue(tid, out t)) continue;
                var f = new Fixture();
                int id = nrOf[top]; if (id <= 0) id = 1;
                while (usedIds.Contains(id)) id++;
                usedIds.Add(id);
                f.Id = id;
                string nm = nameOf[top];
                f.Name = nm.Length == 0 || nm == "Main" || nm == "Fixture" ? t.Name + " " + id : nm;
                f.Type = t.Key; f.T = t;
                f.Universe = kv.Value[0]; f.Address = kv.Value[1];
                data.Fixtures.Add(f);
                usedTypes.Add(t);
                fixtureIdOf[top] = id;
            }
            data.Types = usedTypes.OrderBy(t => t.Key).ToList();

            // ---- stage plan: the page that shows the most fixtures
            try
            {
                var plan = Query(cs, "SELECT l.pageId, o.posX, o.posY, pf.idFixture FROM PlanFixtureObject pf " +
                                     "JOIN PlanObject o ON o.id = pf.idPlanObject JOIN PlanLayer l ON l.id = o.layerId", 120);
                var byPage = plan.Rows.Cast<DataRow>().Where(r => topOf.ContainsKey(G(r, "idFixture")) && fixtureIdOf.ContainsKey(topOf[G(r, "idFixture")]))
                    .GroupBy(r => G(r, "pageId")).OrderByDescending(g => g.Select(r => topOf[G(r, "idFixture")]).Distinct().Count()).FirstOrDefault();
                if (byPage != null)
                    foreach (var g in byPage.GroupBy(r => fixtureIdOf[topOf[G(r, "idFixture")]]))
                    {
                        var f = data.Fixtures.First(x => x.Id == g.Key);
                        f.OnPlan = true;
                        f.PlanX = (float)g.Average(r => D(r, "posX"));
                        f.PlanY = (float)-g.Average(r => D(r, "posY"));   // ONYX y points up the stage
                        data.PlanCount++;
                    }
            }
            catch { }

            // ---- groups (type 0 = user fixture groups)
            try
            {
                var gRows = Query(cs, "SELECT nr, name, CAST(appearance AS nvarchar(200)) AS app FROM FixtureGroup WHERE grouptype = 0 ORDER BY nr", 120);
                var mRows = Query(cs, "SELECT groupNr, idFixture, selectionOrder FROM FixtureGroupMember WHERE grouptype = 0 ORDER BY groupNr, selectionOrder", 120);
                foreach (DataRow r in gRows.Rows)
                {
                    int nr = I(r, "nr", 0);
                    var g = new Group();
                    g.Number = nr;
                    g.Name = S(r, "name");
                    if (g.Name.Length == 0 || g.Name.Contains("UNDEFINED")) g.Name = "Group " + nr;
                    string app = S(r, "app").TrimStart('#');
                    int argb;
                    if (int.TryParse(app, out argb) && argb != -16777216 && argb != 0) g.Color = argb;
                    foreach (DataRow m in mRows.Rows)
                    {
                        if (I(m, "groupNr", -1) != nr) continue;
                        string fid = G(m, "idFixture"); int lid;
                        if (topOf.ContainsKey(fid) && fixtureIdOf.TryGetValue(topOf[fid], out lid) && !g.Ids.Contains(lid)) g.Ids.Add(lid);
                    }
                    if (g.Ids.Count > 0) data.Groups.Add(g);
                }
            }
            catch { }

            // ---- cue lists
            var lcMap = new Dictionary<int, Tuple<int, string, bool>>();   // logical channel -> fixture id, attr, 16-bit
            foreach (DataRow r in lcRows.Rows)
            {
                string fid = G(r, "idFixture"); int lid; ChanInfo ci;
                if (!topOf.ContainsKey(fid) || !fixtureIdOf.TryGetValue(topOf[fid], out lid)) continue;
                if (!chanInfo.TryGetValue(G(r, "idFixtureTypeChannel"), out ci) || ci.Low) continue;
                if (ci.Attr == "Generic") continue;
                var f = data.Fixtures.First(x => x.Id == lid);
                if (!(f.T.Has(ci.Attr) || (ci.Attr == "Dimmer" && f.T.VirtualDimmer))) continue;
                lcMap[I(r, "address", -1)] = Tuple.Create(lid, ci.Attr, I(r, "d_resolution", 8) == 16);
            }

            var onPb = new HashSet<int>();
            try { foreach (DataRow r in Query(cs, "SELECT DISTINCT CueListId FROM PlayBacksV3", 60).Rows) onPb.Add(I(r, "CueListId", -1)); } catch { }
            var lists = new Dictionary<int, OnyxCueList>();
            foreach (DataRow r in Query(cs, "SELECT CueListId, CueListName FROM CueListsV3", 120).Rows)
            {
                var l = new OnyxCueList(); l.Id = I(r, "CueListId", 0); l.Name = S(r, "CueListName");
                if (l.Name.Length == 0) l.Name = "Cuelist " + l.Id;
                l.OnPlayback = onPb.Contains(l.Id);
                lists[l.Id] = l;
            }
            var cueRows = Query(cs, "SELECT CueListId, Row, CueId, CueName, FadeIn, AmountValues, ChannelValues FROM CueValuesV3 ORDER BY CueListId, Row, CueId", 300);
            foreach (DataRow r in cueRows.Rows)
            {
                OnyxCueList l;
                if (!lists.TryGetValue(I(r, "CueListId", -1), out l)) continue;
                var c = new Cue();
                c.Name = S(r, "CueName"); if (c.Name.Length == 0) c.Name = "Cue " + (l.Cues.Count + 1);
                c.Fade = Math.Max(0, I(r, "FadeIn", 0) / 100.0);
                int n = I(r, "AmountValues", 0);
                var blob = r["ChannelValues"] as byte[];
                if (blob != null && n > 0 && blob.Length % n == 0 && blob.Length / n >= 12)
                {
                    int size = blob.Length / n;
                    var vals = new Dictionary<string, FixVal>();
                    for (int i = 0; i < n; i++)
                    {
                        int o = i * size;
                        int lc = BitConverter.ToInt32(blob, o), kind = BitConverter.ToInt32(blob, o + 4), raw = BitConverter.ToInt32(blob, o + 8);
                        if (kind != 0) { data.SkippedFx++; continue; }   // ONYX FX parameters
                        Tuple<int, string, bool> m;
                        if (!lcMap.TryGetValue(lc, out m)) continue;
                        double v = Math.Max(0, Math.Min(1, raw / (m.Item3 ? 65535.0 : 255.0)));
                        string key = m.Item1 + "|" + m.Item2;
                        FixVal fv;
                        if (vals.TryGetValue(key, out fv)) fv.V = Math.Max(fv.V, v);   // parts of one fixture: keep the brightest
                        else vals[key] = new FixVal(m.Item1, m.Item2, v);
                    }
                    c.Values = vals.Values.ToList();
                }
                l.Cues.Add(c);
            }
            data.CueLists = lists.Values.Where(l => l.Cues.Count > 0).OrderBy(l => l.Id).ToList();
            return data;
        }
    }

    // ---------------------------------------------------------------- UI
    public partial class MainForm
    {
        void ImportOnyxShow()
        {
            string path;
            using (var d = new OpenFileDialog())
            {
                d.Title = "Import ONYX show";
                d.Filter = "ONYX show|*.OnyxShow|All files|*.*";
                string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Obsidian\ONYX");
                if (Directory.Exists(docs)) d.InitialDirectory = docs;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.FileName;
            }

            OnyxShowData data = null; Exception err = null;
            using (var wait = new Form())
            {
                wait.Text = "Import ONYX show"; wait.FormBorderStyle = FormBorderStyle.FixedDialog; wait.ControlBox = false;
                wait.StartPosition = FormStartPosition.CenterParent; wait.ShowInTaskbar = false;
                wait.BackColor = Theme.Panel; wait.ForeColor = Theme.Text; wait.Font = new Font("Segoe UI", 9.5f);
                wait.ClientSize = new Size(S(460), S(90));
                var lbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Reading " + Path.GetFileName(path) + "…" };
                wait.Controls.Add(lbl);
                wait.Shown += (s, e) =>
                {
                    var th = new Thread(() =>
                    {
                        try { data = OnyxShowReader.Read(path, msg => { try { wait.BeginInvoke((Action)(() => lbl.Text = msg)); } catch { } }); }
                        catch (Exception ex) { err = ex; }
                        try { wait.BeginInvoke((Action)(() => wait.Close())); } catch { }
                    });
                    th.IsBackground = true; th.Start();
                };
                wait.ShowDialog(this);
            }
            if (err != null) { MessageBox.Show(this, "Couldn't read that ONYX show:\n" + err.Message, "Import ONYX show"); return; }
            if (data == null || data.Fixtures.Count == 0) { MessageBox.Show(this, "No patched fixtures were found in that show.", "Import ONYX show"); return; }

            using (var d = new DialogForm("Import ONYX show — " + data.Name))
            {
                string summary = data.Fixtures.Count + " fixtures  ·  " + data.Types.Count + " fixture types (with full channel layouts)  ·  " +
                                 data.Groups.Count + " groups  ·  " + data.PlanCount + " on the stage plan  ·  " + data.CueLists.Count + " cue lists";
                d.AddRow("", new Label { Text = summary, AutoSize = true, ForeColor = Theme.Text, MaximumSize = new Size(S(700), 0) });
                var list = new CheckedListBox();
                list.Size = new Size(S(700), S(300)); list.CheckOnClick = true; list.IntegralHeight = false;
                list.BackColor = Theme.Input; list.ForeColor = Theme.Text; list.BorderStyle = BorderStyle.FixedSingle;
                foreach (var l in data.CueLists) list.Items.Add(l, data.DefaultPick(l));
                d.AddRow("Cue lists", list);
                var bar = Flow(Btn("All", (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); }),
                               Btn("None", (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); }),
                               Btn("Playbacks + stacks", (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, data.DefaultPick((OnyxCueList)list.Items[i])); }));
                d.AddRow("", bar);
                var chkMove = Chk("Move the LED matrix past the fixtures' universes if they overlap"); chkMove.Checked = true;
                d.AddRow("", chkMove);
                d.AddRow("", new Label
                {
                    Text = "This replaces the current patch, groups and cues (the LED matrix setup and layers are kept). " +
                           "ONYX FX inside cues and presets aren't imported.",
                    AutoSize = true, ForeColor = Theme.Dim, MaximumSize = new Size(S(700), 0)
                });
                if (d.ShowDialog(this) != DialogResult.OK) return;

                foreach (var t in data.Types) Library.AddOrReplace(t);
                var basis = CaptureShow();
                var show = data.ToShow(list.CheckedItems.Cast<OnyxCueList>(), basis);
                show.Patch = engine.Patch;
                bool moved = chkMove.Checked && OnyxShowData.MoveMatrixClear(show.Patch, show.Fixtures);
                ApplyShow(show, null);
                Text = "LumaGrid " + AppInfo.Version + " — " + data.Name + " (from ONYX, not saved yet)";
                MessageBox.Show(this, "Imported " + show.Fixtures.Count + " fixtures, " + show.Groups.Count + " groups and " + show.Cues.Count + " cues." +
                    (moved ? "\n\nThe LED matrix now starts at universe " + show.Patch.StartUniverse + " so it doesn't clash with the fixtures." : "") +
                    "\n\nUse Save as… to keep it as a LumaGrid show.", "Import ONYX show");
            }
        }
    }
}
