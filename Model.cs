using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Beamline
{
    public enum Protocol { ArtNet, sACN, DDP }
    public enum Wiring { Horizontal, Vertical }
    public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }
    public enum ColorOrder { RGB, RBG, GRB, GBR, BRG, BGR }
    public enum SourceType { None, Effect, Video, Camera, Screen, Image, Text }
    public enum BlendMode { Normal, Add, Screen, Multiply, Lighten, Subtract }
    public enum FitMode { Fill, Fit, Stretch }
    public enum TestPattern { Off, WiringWalk, UniverseColors, PanelColors, RGBCycle, White }

    public class PatchSettings
    {
        public int Width = 32;
        public int Height = 16;
        public int PanelsX = 1;
        public int PanelsY = 1;
        public Wiring Wiring = Wiring.Horizontal;
        public Corner StartCorner = Corner.TopLeft;
        public bool Serpentine = true;
        public ColorOrder Order = ColorOrder.RGB;
        public Protocol Protocol = Protocol.ArtNet;
        public string TargetIP = "255.255.255.255";
        public int StartUniverse = 1;
        public int PixelsPerUniverse = 170;
        public string UniverseIPs = "";
        public double Gamma = 2.2;
        public int Fps = 40;
        public bool MatrixEnabled = true;   // send the LED matrix out
        public bool MatrixDdp = false;      // matrix via DDP instead of universes
        public string DdpIP = "";

        public const int MaxUniverses = 64;

        public PatchSettings Clone() { return (PatchSettings)MemberwiseClone(); }

        [XmlIgnore] public int PixelCount { get { return Width * Height; } }
        [XmlIgnore] public int UniverseCount
        {
            get { int ppu = Math.Max(1, Math.Min(170, PixelsPerUniverse)); return (PixelCount + ppu - 1) / ppu; }
        }

        public void Sanitize()
        {
            Width = Clamp(Width, 1, 512); Height = Clamp(Height, 1, 512);
            PanelsX = Clamp(PanelsX, 1, Width); PanelsY = Clamp(PanelsY, 1, Height);
            if (Width % PanelsX != 0) PanelsX = 1;
            if (Height % PanelsY != 0) PanelsY = 1;
            PixelsPerUniverse = Clamp(PixelsPerUniverse, 1, 170);
            StartUniverse = Clamp(StartUniverse, 0, 63999);
            Fps = Clamp(Fps, 5, 120);
            if (Gamma < 1.0) Gamma = 1.0; if (Gamma > 3.5) Gamma = 3.5;
            if (TargetIP == null) TargetIP = "";
            if (UniverseIPs == null) UniverseIPs = "";
            if (DdpIP == null) DdpIP = "";
            if (Protocol == Protocol.DDP)   // older shows: DDP was a protocol choice
            {
                MatrixDdp = true;
                if (DdpIP.Length == 0) DdpIP = TargetIP;
                Protocol = Protocol.ArtNet;
            }
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    public class LayerSettings
    {
        public string Name = "Layer";
        public bool Enabled = true;
        public SourceType Source = SourceType.None;
        public string Effect = "Rainbow";
        public string FilePath = "";
        public string Device = "";
        public string Text = "BEAMLINE";
        public int RegionX = 0, RegionY = 0, RegionW = 640, RegionH = 360;
        public int Color1 = unchecked((int)0xFFFF2060);
        public int Color2 = unchecked((int)0xFF2040FF);
        public double Speed = 1.0;
        public int Size = 50;
        public int Angle = 0;
        public int Opacity = 100;
        public BlendMode Blend = BlendMode.Normal;
        public FitMode Fit = FitMode.Fill;
        public bool FlipH = false, FlipV = false;

        [XmlIgnore] public double Phase;

        public LayerSettings Clone() { return (LayerSettings)MemberwiseClone(); }

        // Identifies the running source object. When it changes, the engine opens a new source.
        public string SourceKey(int index, int w, int h)
        {
            string wh = "|" + w + "x" + h;
            switch (Source)
            {
                case SourceType.Effect: return "fx|" + index + "|" + Effect + wh;
                case SourceType.Video: return "vid|" + FilePath + "|" + Fit + wh;
                case SourceType.Camera: return "cam|" + Device + "|" + Fit + wh;
                case SourceType.Screen: return "scr|" + index + wh;
                case SourceType.Image: return "img|" + FilePath + "|" + Fit + wh;
                case SourceType.Text: return "txt|" + index + wh;
                default: return null;
            }
        }

        public string Describe()
        {
            switch (Source)
            {
                case SourceType.Effect: return "Effect: " + Effect;
                case SourceType.Video: return "Video: " + ShortName(FilePath);
                case SourceType.Camera: return "Camera: " + (Device.Length > 0 ? Device : "(none)");
                case SourceType.Screen: return "Screen " + RegionW + "x" + RegionH;
                case SourceType.Image: return "Image: " + ShortName(FilePath);
                case SourceType.Text: return "Text: " + Text;
                default: return "Empty";
            }
        }

        static string ShortName(string p)
        {
            if (string.IsNullOrEmpty(p)) return "(none)";
            try { return System.IO.Path.GetFileName(p); } catch { return p; }
        }

        public static List<LayerSettings> CloneList(List<LayerSettings> src)
        {
            var l = new List<LayerSettings>();
            foreach (var s in src) l.Add(s.Clone());
            return l;
        }

        public static List<LayerSettings> Defaults()
        {
            var l = new List<LayerSettings>();
            for (int i = 0; i < Engine.LayerCount; i++)
            {
                var s = new LayerSettings();
                s.Name = "Layer " + (i + 1);
                s.Blend = i == 0 ? BlendMode.Normal : BlendMode.Add;
                l.Add(s);
            }
            l[0].Source = SourceType.Effect; l[0].Effect = "Plasma";
            return l;
        }
    }

    public class Cue
    {
        public string Name = "Cue";
        public double Fade = 2.0;
        [XmlAttribute] public string List = "";   // cue list it came from (Onyx import)
        [XmlAttribute] public bool Block;         // first cue of a cue list: tracking restarts here
        public List<LayerSettings> Layers = new List<LayerSettings>();
        public List<FixVal> Values = new List<FixVal>();
        public List<FxDef> Fx = new List<FxDef>();
    }

    [XmlRoot("LumaGridShow")]   // root name kept from the LumaGrid days so older shows still open
    public class ShowFile
    {
        public PatchSettings Patch = new PatchSettings();
        public List<LayerSettings> Layers = new List<LayerSettings>();
        public List<Cue> Cues = new List<Cue>();
        public int Master = 100;
        public string FfmpegPath = "";
        public List<Fixture> Fixtures = new List<Fixture>();
        public List<FixtureType> Types = new List<FixtureType>();
        public List<Group> Groups = new List<Group>();
        public List<Preset> Presets = new List<Preset>();
    }
}
