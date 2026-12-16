using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace Beamline
{
    public enum Family { Intensity, Color, Position, Beam, Control }

    public static class Attrs
    {
        public static readonly string[] All = {
            "Dimmer", "Shutter",
            "Red", "Green", "Blue", "White", "Amber", "UV", "Lime", "CoolWhite", "WarmWhite", "Cyan", "Magenta", "Yellow", "CTO", "ColorWheel",
            "Pan", "Tilt",
            "Gobo", "GoboRotate", "Prism", "Zoom", "Focus", "Iris", "Frost",
            "Speed", "Control", "Generic"
        };

        public static Family FamilyOf(string a)
        {
            switch (a)
            {
                case "Dimmer": case "Shutter": return Family.Intensity;
                case "Red": case "Green": case "Blue": case "White": case "Amber": case "UV":
                case "Lime": case "CoolWhite": case "WarmWhite":
                case "Cyan": case "Magenta": case "Yellow": case "CTO": case "ColorWheel": return Family.Color;
                case "Pan": case "Tilt": return Family.Position;
                case "Gobo": case "GoboRotate": case "Prism": case "Zoom": case "Focus": case "Iris": case "Frost": return Family.Beam;
                default: return Family.Control;
            }
        }

        // additive color channels that a "virtual dimmer" scales when the fixture has no dimmer channel
        public static bool IsMix(string a)
        {
            return a == "Red" || a == "Green" || a == "Blue" || a == "White" || a == "Amber" || a == "UV"
                || a == "Lime" || a == "CoolWhite" || a == "WarmWhite";
        }

        public static string Label(string a)
        {
            switch (a)
            {
                case "ColorWheel": return "Color wheel";
                case "GoboRotate": return "Gobo rotate";
                case "Shutter": return "Shutter / strobe";
                case "CoolWhite": return "Cool white";
                case "WarmWhite": return "Warm white";
                default: return a;
            }
        }
    }

    public class ChannelRange
    {
        [XmlAttribute] public string Name = "";
        [XmlAttribute] public int From;
        [XmlAttribute] public int To;
        public ChannelRange() { }
        public ChannelRange(string n, int f, int t) { Name = n; From = f; To = t; }
        public double Mid { get { return (From + To) / 2.0 / 255.0; } }
    }

    public class ChannelDef
    {
        [XmlAttribute] public string Attr = "Generic";
        [XmlAttribute] public bool Fine;          // 16-bit: coarse then fine channel
        [XmlAttribute] public bool Low;           // this channel is the fine (low) byte of Attr, anywhere in the footprint
        [XmlAttribute] public int Default;        // 0-255
        [XmlAttribute] public int Highlight = -1; // value used by Highlight/Locate, -1 = default
        public List<ChannelRange> Ranges = new List<ChannelRange>();

        public string RangesText
        {
            get { return string.Join("; ", Ranges.Select(r => r.Name + ":" + r.From + "-" + r.To).ToArray()); }
        }

        public static List<ChannelRange> ParseRanges(string s)
        {
            var l = new List<ChannelRange>();
            if (string.IsNullOrEmpty(s)) return l;
            foreach (string part in s.Split(';'))
            {
                int c = part.LastIndexOf(':');
                if (c <= 0) continue;
                string[] ft = part.Substring(c + 1).Split('-');
                int f, t;
                if (ft.Length == 2 && int.TryParse(ft[0].Trim(), out f) && int.TryParse(ft[1].Trim(), out t))
                    l.Add(new ChannelRange(part.Substring(0, c).Trim(), Math.Max(0, Math.Min(255, f)), Math.Max(0, Math.Min(255, t))));
            }
            return l;
        }
    }

    public class FixtureType
    {
        [XmlAttribute] public string Manufacturer = "Generic";
        [XmlAttribute] public string Name = "";
        [XmlAttribute] public string Mode = "";
        public List<ChannelDef> Channels = new List<ChannelDef>();
        [XmlIgnore] public bool BuiltIn;

        [XmlIgnore] public string Key { get { return Manufacturer + " / " + Name + (string.IsNullOrEmpty(Mode) ? "" : " (" + Mode + ")"); } }
        [XmlIgnore] public int Footprint { get { int n = 0; foreach (var c in Channels) n += c.Fine ? 2 : 1; return n; } }
        public bool Has(string a) { foreach (var c in Channels) if (c.Attr == a) return true; return false; }
        public ChannelDef Get(string a) { foreach (var c in Channels) if (c.Attr == a && !c.Low) return c; return null; }
        public bool HasLow(string a) { foreach (var c in Channels) if (c.Attr == a && c.Low) return true; return false; }
        // a placeholder from patch import: Dimmer then Generic channels only
        [XmlIgnore] public bool IsPlaceholder { get { return !BuiltIn && Channels.Skip(1).All(c => c.Attr == "Generic"); } }
        [XmlIgnore] public bool VirtualDimmer { get { return !Has("Dimmer") && Channels.Any(c => Attrs.IsMix(c.Attr)); } }
        [XmlIgnore] public bool HasRgb { get { return Has("Red") && Has("Green") && Has("Blue"); } }

        // Attributes the programmer can set (includes the virtual dimmer)
        public List<string> Attributes()
        {
            var l = new List<string>();
            if (VirtualDimmer) l.Add("Dimmer");
            foreach (var c in Channels) if (!l.Contains(c.Attr)) l.Add(c.Attr);
            return l;
        }

        public FixtureType Clone()
        {
            var t = (FixtureType)MemberwiseClone();
            t.Channels = new List<ChannelDef>();
            foreach (var c in Channels)
            {
                var d = (ChannelDef)c.MemberwiseCloneDef();
                t.Channels.Add(d);
            }
            t.BuiltIn = false;
            return t;
        }
    }

    static class ChannelDefExt
    {
        public static ChannelDef MemberwiseCloneDef(this ChannelDef c)
        {
            var d = new ChannelDef();
            d.Attr = c.Attr; d.Fine = c.Fine; d.Low = c.Low; d.Default = c.Default; d.Highlight = c.Highlight;
            foreach (var r in c.Ranges) d.Ranges.Add(new ChannelRange(r.Name, r.From, r.To));
            return d;
        }
    }

    // ---------------------------------------------------------------- library
    public static class Library
    {
        static List<FixtureType> user = new List<FixtureType>();
        static readonly List<FixtureType> builtins = MakeBuiltins();
        public static readonly string UserPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixtures.xml");

        public static IEnumerable<FixtureType> All { get { return builtins.Concat(user); } }
        public static List<FixtureType> User { get { return user; } }

        public static FixtureType Find(string key)
        {
            foreach (var t in All) if (t.Key == key) return t;
            return null;
        }

        public static void LoadUser()
        {
            try
            {
                if (!File.Exists(UserPath)) return;
                var xs = new XmlSerializer(typeof(List<FixtureType>));
                using (var f = File.OpenRead(UserPath)) user = (List<FixtureType>)xs.Deserialize(f);
            }
            catch { user = new List<FixtureType>(); }
        }

        public static void SaveUser()
        {
            try
            {
                var xs = new XmlSerializer(typeof(List<FixtureType>));
                using (var f = File.Create(UserPath)) xs.Serialize(f, user);
            }
            catch { }
        }

        public static void AddOrReplace(FixtureType t)
        {
            user.RemoveAll(u => u.Key == t.Key);
            user.Add(t);
            SaveUser();
        }

        // types carried inside a show file that this PC doesn't have yet
        public static void Merge(IEnumerable<FixtureType> types)
        {
            if (types == null) return;
            bool changed = false;
            foreach (var t in types)
            {
                var have = Find(t.Key);
                if (have == null) { user.Add(t); changed = true; }
                else if (have.IsPlaceholder && !t.IsPlaceholder) { user.Remove(have); user.Add(t); changed = true; }
            }
            if (changed) SaveUser();
        }

        static ChannelDef C(string attr, int def = 0, bool fine = false, string ranges = null, int hi = -1)
        {
            var c = new ChannelDef(); c.Attr = attr; c.Default = def; c.Fine = fine; c.Highlight = hi;
            c.Ranges = ChannelDef.ParseRanges(ranges);
            return c;
        }

        static FixtureType T(string name, string mode, params ChannelDef[] chs)
        {
            var t = new FixtureType(); t.Manufacturer = "Generic"; t.Name = name; t.Mode = mode; t.BuiltIn = true;
            t.Channels.AddRange(chs);
            return t;
        }

        const string Wheel = "Open:0-9;Red:10-19;Orange:20-29;Yellow:30-39;Green:40-49;Cyan:50-59;Blue:60-69;Magenta:70-79;Pink:80-89;UV:90-99;Rainbow spin:128-255";
        const string Gobos = "Open:0-7;Gobo 1:8-15;Gobo 2:16-23;Gobo 3:24-31;Gobo 4:32-39;Gobo 5:40-47;Gobo 6:48-55;Gobo 7:56-63;Shake:64-127;Scroll:128-255";
        const string MhShutter = "Closed:0-7;Open:8-15;Strobe slow-fast:16-131;Open:132-255";
        const string ParStrobe = "Off:0-9;Strobe slow-fast:10-255";
        const string Prism = "Off:0-127;Prism:128-191;Prism rotate:192-255";

        static List<FixtureType> MakeBuiltins()
        {
            return new List<FixtureType> {
                T("Dimmer", "1ch", C("Dimmer")),
                T("RGB Par", "3ch", C("Red"), C("Green"), C("Blue")),
                T("RGB Par", "4ch DRGB", C("Dimmer"), C("Red"), C("Green"), C("Blue")),
                T("RGBW Par", "4ch", C("Red"), C("Green"), C("Blue"), C("White")),
                T("RGBW Par", "7ch", C("Dimmer"), C("Red"), C("Green"), C("Blue"), C("White"), C("Shutter", 0, false, ParStrobe), C("Control")),
                T("RGBAW+UV Par", "6ch", C("Red"), C("Green"), C("Blue"), C("White"), C("Amber"), C("UV")),
                T("RGBAW+UV Par", "8ch", C("Dimmer"), C("Red"), C("Green"), C("Blue"), C("White"), C("Amber"), C("UV"), C("Shutter", 0, false, ParStrobe)),
                T("Moving Head Spot", "13ch",
                    C("Pan", 128, true), C("Tilt", 128, true), C("Speed"), C("Dimmer"),
                    C("Shutter", 255, false, MhShutter), C("ColorWheel", 0, false, Wheel), C("Gobo", 0, false, Gobos),
                    C("GoboRotate"), C("Prism", 0, false, Prism), C("Focus", 128), C("Control")),
                T("Moving Head Wash", "14ch",
                    C("Pan", 128, true), C("Tilt", 128, true), C("Speed"), C("Dimmer"),
                    C("Shutter", 255, false, MhShutter), C("Red"), C("Green"), C("Blue"), C("White"), C("Zoom", 128), C("Control")),
                T("Moving Head Beam", "12ch",
                    C("Pan", 128, true), C("Tilt", 128, true), C("Speed"), C("Dimmer"),
                    C("Shutter", 255, false, MhShutter), C("ColorWheel", 0, false, Wheel), C("Gobo", 0, false, Gobos), C("Prism", 0, false, Prism), C("Focus", 128)),
                T("LED Bar RGB", "3ch", C("Red"), C("Green"), C("Blue")),
                T("Strobe", "2ch", C("Dimmer"), C("Shutter", 0, false, ParStrobe)),
                T("Blinder", "1ch", C("Dimmer")),
                T("Fog / Haze", "1ch", C("Control")),
            };
        }
    }

    // ---------------------------------------------------------------- patch & programming data
    public class Fixture
    {
        [XmlAttribute] public int Id;
        [XmlAttribute] public string Name = "";
        [XmlAttribute] public string Type = "";
        [XmlAttribute] public int Universe = 1;
        [XmlAttribute] public int Address = 1;
        [XmlAttribute] public int MapX = -1;
        [XmlAttribute] public int MapY = -1;
        [XmlAttribute] public bool InvertPan;
        [XmlAttribute] public bool InvertTilt;
        [XmlAttribute] public bool OnPlan;        // has a stage-plan position
        [XmlAttribute] public float PlanX;
        [XmlAttribute] public float PlanY;        // screen-down
        [XmlIgnore] public FixtureType T;
        [XmlIgnore] public bool Mapped { get { return MapX >= 0 && MapY >= 0; } }
        public Fixture Clone() { return (Fixture)MemberwiseClone(); }
    }

    public class FixVal
    {
        [XmlAttribute] public int Id;
        [XmlAttribute] public string Attr;
        [XmlAttribute] public double V;
        public FixVal() { }
        public FixVal(int id, string a, double v) { Id = id; Attr = a; V = v; }
    }

    public class FxDef
    {
        public static readonly string[] Types = { "Dimmer sine", "Dimmer chase", "Dimmer random", "Rainbow", "Circle", "Pan sweep", "Tilt sweep" };
        [XmlAttribute] public string Type = "Dimmer sine";
        [XmlAttribute] public double Speed = 0.5;   // cycles per second
        [XmlAttribute] public double Size = 1.0;    // 0..1
        [XmlAttribute] public double Spread = 1.0;  // 0..1 of a cycle spread across the fixtures
        public List<int> Ids = new List<int>();
        public FxDef Clone() { var f = (FxDef)MemberwiseClone(); f.Ids = new List<int>(Ids); return f; }
        public override string ToString()
        {
            return Type + "  ·  " + Ids.Count + " fixt  ·  " + Speed.ToString("0.00") + " Hz  ·  size " + (int)(Size * 100) + "%  ·  spread " + (int)(Spread * 100) + "%";
        }
    }

    public class Group
    {
        [XmlAttribute] public string Name = "";
        [XmlAttribute] public int Number;   // slot in the group grid (1-based, 0 = next free)
        [XmlAttribute] public int Color;    // ARGB of the colour strip, 0 = none
        public List<int> Ids = new List<int>();
    }

    public class Preset
    {
        [XmlAttribute] public string Name = "";
        [XmlAttribute] public Family Family;
        public List<FixVal> Values = new List<FixVal>();
    }

    // ---------------------------------------------------------------- live rig: programmer + playback -> DMX
    public class Rig
    {
        public readonly object Lock = new object();
        public List<Fixture> Fixtures = new List<Fixture>();
        public readonly Dictionary<int, Dictionary<string, double>> Prog = new Dictionary<int, Dictionary<string, double>>();
        public readonly List<FxDef> ProgFx = new List<FxDef>();
        public volatile List<int> Selection = new List<int>();   // replaced, never mutated
        public volatile bool Highlight;

        Dictionary<int, Dictionary<string, double>> pbFrom = new Dictionary<int, Dictionary<string, double>>();
        Dictionary<int, Dictionary<string, double>> pbTarget = new Dictionary<int, Dictionary<string, double>>();
        Dictionary<int, Dictionary<string, double>> pbNow = new Dictionary<int, Dictionary<string, double>>();
        List<FxDef> pbFx = new List<FxDef>();
        double pbFade, pbPos;
        double clock;
        readonly Random rnd = new Random();
        readonly Dictionary<long, double> randomState = new Dictionary<long, double>();

        // last computed values per fixture (for the fixture view)
        public Dictionary<int, Dictionary<string, double>> Out = new Dictionary<int, Dictionary<string, double>>();

        public Fixture ById(int id) { foreach (var f in Fixtures) if (f.Id == id) return f; return null; }

        public void Resolve()
        {
            foreach (var f in Fixtures) f.T = Library.Find(f.Type);
        }

        public static double DefaultOf(Fixture f, string attr)
        {
            if (f.T == null) return 0;
            if (attr == "Dimmer" && f.Mapped) return 1;
            var c = f.T.Get(attr);
            return c == null ? 0 : c.Default / 255.0;
        }

        // ---- programmer edits (call from UI thread)
        public void Set(IEnumerable<int> ids, string attr, double v)
        {
            lock (Lock)
                foreach (int id in ids) SetOne(id, attr, v);
        }

        public void SetOne(int id, string attr, double v)
        {
            var f = ById(id);
            if (f == null || f.T == null) return;
            if (!(f.T.Has(attr) || (attr == "Dimmer" && f.T.VirtualDimmer))) return;
            Dictionary<string, double> d;
            if (!Prog.TryGetValue(id, out d)) { d = new Dictionary<string, double>(); Prog[id] = d; }
            d[attr] = Math.Max(0, Math.Min(1, v));
        }

        public void Release(IEnumerable<int> ids, string attr)
        {
            lock (Lock)
                foreach (int id in ids)
                {
                    Dictionary<string, double> d;
                    if (Prog.TryGetValue(id, out d)) { d.Remove(attr); if (d.Count == 0) Prog.Remove(id); }
                }
        }

        public void ClearProgrammer()
        {
            lock (Lock) { Prog.Clear(); ProgFx.Clear(); }
        }

        public int ProgCount
        {
            get { lock (Lock) { int n = 0; foreach (var d in Prog.Values) n += d.Count; return n; } }
        }

        public bool InProg(int id, string attr)
        {
            lock (Lock) { Dictionary<string, double> d; return Prog.TryGetValue(id, out d) && d.ContainsKey(attr); }
        }

        public bool InProg(int id)
        {
            lock (Lock) { if (Prog.ContainsKey(id)) return true; foreach (var fx in ProgFx) if (fx.Ids.Contains(id)) return true; return false; }
        }

        public double Current(int id, string attr)
        {
            lock (Lock)
            {
                Dictionary<string, double> d; double v;
                if (Prog.TryGetValue(id, out d) && d.TryGetValue(attr, out v)) return v;
                if (Out.TryGetValue(id, out d) && d.TryGetValue(attr, out v)) return v;
                var f = ById(id);
                return f == null ? 0 : DefaultOf(f, attr);
            }
        }

        public List<FixVal> Snapshot(Func<int, string, bool> filter)
        {
            var l = new List<FixVal>();
            lock (Lock)
                foreach (var kv in Prog)
                    foreach (var av in kv.Value)
                        if (filter == null || filter(kv.Key, av.Key)) l.Add(new FixVal(kv.Key, av.Key, av.Value));
            return l;
        }

        public void Load(IEnumerable<FixVal> vals, ICollection<int> onlyIds)
        {
            lock (Lock)
                foreach (var v in vals)
                    if (onlyIds == null || onlyIds.Count == 0 || onlyIds.Contains(v.Id)) SetOne(v.Id, v.Attr, v.V);
        }

        // Set an RGB color the best way each fixture can show it
        public void SetColor(IEnumerable<int> ids, double r, double g, double b)
        {
            lock (Lock)
                foreach (int id in ids)
                {
                    var f = ById(id);
                    if (f == null || f.T == null) continue;
                    var t = f.T;
                    if (t.HasRgb)
                    {
                        SetOne(id, "Red", r); SetOne(id, "Green", g); SetOne(id, "Blue", b);
                        if (t.Has("White")) SetOne(id, "White", Math.Min(r, Math.Min(g, b)));
                        if (t.Has("Amber")) SetOne(id, "Amber", 0);
                        if (t.Has("UV")) SetOne(id, "UV", 0);
                    }
                    else if (t.Has("Cyan") && t.Has("Magenta") && t.Has("Yellow"))
                    {
                        double mx = Math.Max(r, Math.Max(g, b));
                        if (mx > 0) { r /= mx; g /= mx; b /= mx; }
                        SetOne(id, "Cyan", 1 - r); SetOne(id, "Magenta", 1 - g); SetOne(id, "Yellow", 1 - b);
                    }
                    else if (t.Has("ColorWheel"))
                    {
                        var c = t.Get("ColorWheel");
                        ChannelRange best = null; double bd = 1e9;
                        foreach (var rg in c.Ranges)
                        {
                            double cr, cg, cb;
                            if (!ColorNames.TryGet(rg.Name, out cr, out cg, out cb)) continue;
                            double d = (cr - r) * (cr - r) + (cg - g) * (cg - g) + (cb - b) * (cb - b);
                            if (d < bd) { bd = d; best = rg; }
                        }
                        if (best != null) SetOne(id, "ColorWheel", best.Mid);
                    }
                    else if (t.Has("White")) SetOne(id, "White", Math.Max(r, Math.Max(g, b)));
                }
        }

        // ---- playback
        public void Go(List<Cue> cues, int idx, double fade)
        {
            var target = new Dictionary<int, Dictionary<string, double>>();
            int from = 0;                                             // tracking starts at the cue list's first (block) cue
            for (int i = Math.Min(idx, cues.Count - 1); i > 0; i--) if (cues[i].Block) { from = i; break; }
            for (int i = from; i <= idx && i < cues.Count; i++)       // tracking: later cues override earlier ones
                if (cues[i].Values != null)
                    foreach (var v in cues[i].Values) Put(target, v.Id, v.Attr, v.V);
            var fx = new List<FxDef>();
            if (idx >= 0 && idx < cues.Count && cues[idx].Fx != null) foreach (var f in cues[idx].Fx) fx.Add(f.Clone());
            lock (Lock)
            {
                pbFrom = pbNow; pbTarget = target; pbFx = fx;
                pbFade = Math.Max(0, fade); pbPos = 0;
            }
        }

        public void ReleasePlayback(double fade)
        {
            lock (Lock)
            {
                pbFrom = pbNow; pbTarget = new Dictionary<int, Dictionary<string, double>>(); pbFx = new List<FxDef>();
                pbFade = Math.Max(0, fade); pbPos = 0;
            }
        }

        static void Put(Dictionary<int, Dictionary<string, double>> d, int id, string a, double v)
        {
            Dictionary<string, double> m;
            if (!d.TryGetValue(id, out m)) { m = new Dictionary<string, double>(); d[id] = m; }
            m[a] = v;
        }

        static bool TryGet(Dictionary<int, Dictionary<string, double>> d, int id, string a, out double v)
        {
            Dictionary<string, double> m; v = 0;
            return d.TryGetValue(id, out m) && m.TryGetValue(a, out v);
        }

        // Called by the engine thread every frame.
        // pixels = matrix composite (xy order, bytes), mul = grand master (0..1)
        public void Compute(double dt, byte[] pixels, int pw, int ph, float mul, Dictionary<int, byte[]> universes)
        {
            lock (Lock)
            {
                clock += dt;
                pbPos += dt;
                double a = pbFade > 0 ? Math.Min(1, pbPos / pbFade) : 1;
                var now = new Dictionary<int, Dictionary<string, double>>();
                var byId = new Dictionary<int, Fixture>();
                foreach (var f in Fixtures) byId[f.Id] = f;
                foreach (var kv in pbTarget)
                    foreach (var av in kv.Value)
                    {
                        Fixture f; double from;
                        if (!byId.TryGetValue(kv.Key, out f)) continue;
                        if (!TryGet(pbFrom, kv.Key, av.Key, out from)) from = DefaultOf(f, av.Key);
                        Put(now, kv.Key, av.Key, from + (av.Value - from) * a);
                    }
                if (a < 1)
                    foreach (var kv in pbFrom)
                        foreach (var av in kv.Value)
                        {
                            double tmp; Fixture f;
                            if (TryGet(pbTarget, kv.Key, av.Key, out tmp) || !byId.TryGetValue(kv.Key, out f)) continue;
                            double def = DefaultOf(f, av.Key);
                            Put(now, kv.Key, av.Key, av.Value + (def - av.Value) * a);
                        }
                pbNow = now;

                var sel = Selection;
                var outAll = new Dictionary<int, Dictionary<string, double>>();
                foreach (var f in Fixtures)
                {
                    if (f.T == null) continue;
                    var vals = new Dictionary<string, double>();
                    foreach (var at in f.T.Attributes()) vals[at] = DefaultOf(f, at);
                    Dictionary<string, double> m;
                    if (now.TryGetValue(f.Id, out m)) foreach (var av in m) vals[av.Key] = av.Value;
                    foreach (var fx in pbFx) ApplyFx(fx, f, vals);
                    if (Prog.TryGetValue(f.Id, out m)) foreach (var av in m) vals[av.Key] = av.Value;
                    foreach (var fx in ProgFx) ApplyFx(fx, f, vals);

                    if (f.Mapped && pixels != null && f.MapX < pw && f.MapY < ph && f.T.HasRgb)
                    {
                        int i = (f.MapY * pw + f.MapX) * 3;
                        if (i + 2 < pixels.Length)
                        {
                            vals["Red"] = pixels[i] / 255.0; vals["Green"] = pixels[i + 1] / 255.0; vals["Blue"] = pixels[i + 2] / 255.0;
                            if (f.T.Has("White")) vals["White"] = 0;
                        }
                    }

                    if (Highlight && sel.Contains(f.Id))
                    {
                        vals["Dimmer"] = 1;
                        foreach (var c in f.T.Channels)
                        {
                            if (c.Attr == "Red" || c.Attr == "Green" || c.Attr == "Blue" || c.Attr == "White") vals[c.Attr] = 1;
                            else if (c.Attr == "Amber" || c.Attr == "UV" || c.Attr == "Cyan" || c.Attr == "Magenta" || c.Attr == "Yellow" || c.Attr == "CTO") vals[c.Attr] = 0;
                            else if (c.Attr == "Shutter" || c.Attr == "ColorWheel" || c.Attr == "Gobo" || c.Attr == "Prism")
                                vals[c.Attr] = (c.Highlight >= 0 ? c.Highlight : c.Default) / 255.0;
                        }
                    }
                    double dim;
                    if (vals.TryGetValue("Dimmer", out dim)) vals["Dimmer"] = dim * mul;
                    outAll[f.Id] = vals;
                    WriteDmx(f, vals, universes);
                }
                Out = outAll;
            }
        }

        void ApplyFx(FxDef fx, Fixture f, Dictionary<string, double> vals)
        {
            int i = fx.Ids.IndexOf(f.Id);
            if (i < 0) return;
            int n = Math.Max(1, fx.Ids.Count);
            double ph = clock * fx.Speed + fx.Spread * i / n;
            double frac = ph - Math.Floor(ph);
            double wave = 0.5 - 0.5 * Math.Cos(2 * Math.PI * ph);
            double sz = fx.Size;
            bool hasDim = vals.ContainsKey("Dimmer");
            switch (fx.Type)
            {
                case "Dimmer sine":
                    if (hasDim) vals["Dimmer"] = (1 - sz) + sz * wave; break;
                case "Dimmer chase":
                    {
                        double width = fx.Spread > 0 ? Math.Max(0.08, 1.0 / n) : 0.5;
                        if (hasDim) vals["Dimmer"] = frac < width ? 1 : 1 - sz;
                        break;
                    }
                case "Dimmer random":
                    {
                        long key = ((long)fx.GetHashCode() << 20) ^ f.Id;
                        long step = (long)Math.Floor(clock * fx.Speed * 4);
                        double v;
                        if (!randomState.TryGetValue(key, out v) || (long)Math.Floor(v) != step)
                            randomState[key] = v = step + rnd.NextDouble() * 0.999;
                        if (hasDim) vals["Dimmer"] = (1 - sz) + sz * (v - Math.Floor(v));
                        break;
                    }
                case "Rainbow":
                    if (f.T.HasRgb)
                    {
                        float r, g, b;
                        Px.Hsv((float)frac, (float)sz, 1, out r, out g, out b);
                        vals["Red"] = r; vals["Green"] = g; vals["Blue"] = b;
                        if (vals.ContainsKey("White")) vals["White"] = 0;
                    }
                    break;
                case "Circle":
                    Offset(vals, "Pan", sz * 0.15 * Math.Cos(2 * Math.PI * ph));
                    Offset(vals, "Tilt", sz * 0.15 * Math.Sin(2 * Math.PI * ph));
                    break;
                case "Pan sweep": Offset(vals, "Pan", sz * 0.25 * Math.Sin(2 * Math.PI * ph)); break;
                case "Tilt sweep": Offset(vals, "Tilt", sz * 0.25 * Math.Sin(2 * Math.PI * ph)); break;
            }
        }

        static void Offset(Dictionary<string, double> vals, string a, double d)
        {
            double v;
            if (vals.TryGetValue(a, out v)) vals[a] = Math.Max(0, Math.Min(1, v + d));
        }

        static void WriteDmx(Fixture f, Dictionary<string, double> vals, Dictionary<int, byte[]> universes)
        {
            if (f.Universe < 0 || f.Address < 1) return;
            byte[] u;
            if (!universes.TryGetValue(f.Universe, out u)) { u = new byte[512]; universes[f.Universe] = u; }
            int ch = f.Address - 1;
            double dim = 1;
            bool virt = f.T.VirtualDimmer;
            if (virt) vals.TryGetValue("Dimmer", out dim);
            foreach (var c in f.T.Channels)
            {
                double v;
                if (!vals.TryGetValue(c.Attr, out v)) v = c.Default / 255.0;
                if (virt && Attrs.IsMix(c.Attr)) v *= dim;
                if ((c.Attr == "Pan" && f.InvertPan) || (c.Attr == "Tilt" && f.InvertTilt)) v = 1 - v;
                v = v < 0 ? 0 : (v > 1 ? 1 : v);
                if (c.Low || f.T.HasLow(c.Attr))
                {
                    int x = (int)Math.Round(v * 65535);
                    if (ch < 512) u[ch] = c.Low ? (byte)(x & 0xFF) : (byte)(x >> 8);
                    ch++;
                }
                else if (c.Fine)
                {
                    int x = (int)Math.Round(v * 65535);
                    if (ch < 512) u[ch] = (byte)(x >> 8);
                    if (ch + 1 < 512) u[ch + 1] = (byte)(x & 0xFF);
                    ch += 2;
                }
                else
                {
                    if (ch < 512) u[ch] = (byte)Math.Round(v * 255);
                    ch++;
                }
            }
        }
    }

    public static class ColorNames
    {
        public static bool TryGet(string name, out double r, out double g, out double b)
        {
            string n = (name ?? "").ToLowerInvariant();
            r = g = b = 0;
            if (n.Contains("open") || n.Contains("white")) { r = g = b = 1; return true; }
            if (n.Contains("red")) { r = 1; return true; }
            if (n.Contains("orange")) { r = 1; g = 0.5; return true; }
            if (n.Contains("yellow")) { r = 1; g = 1; return true; }
            if (n.Contains("green")) { g = 1; return true; }
            if (n.Contains("cyan")) { g = 1; b = 1; return true; }
            if (n.Contains("blue")) { b = 1; return true; }
            if (n.Contains("magenta")) { r = 1; b = 1; return true; }
            if (n.Contains("pink")) { r = 1; g = 0.4; b = 0.7; return true; }
            if (n.Contains("uv") || n.Contains("purple")) { r = 0.4; b = 1; return true; }
            return false;
        }
    }
}
