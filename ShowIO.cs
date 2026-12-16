using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace Beamline
{
    // Reading, writing and defaulting show files. Shared by the Windows and macOS builds.
    public static class ShowIO
    {
        public static ShowFile Load(string path)
        {
            var xs = new XmlSerializer(typeof(ShowFile));
            using (var f = File.OpenRead(path)) return (ShowFile)xs.Deserialize(f);
        }

        // write to a temp file first so a crash mid-save never leaves a half-written show
        public static void Save(string path, ShowFile show)
        {
            var xs = new XmlSerializer(typeof(ShowFile));
            string tmp = path + ".tmp";
            using (var f = File.Create(tmp)) xs.Serialize(f, show);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        // last session: Beamline.show.xml, else the pre-rename LumaGrid.show.xml, else null
        public static ShowFile LoadAutosave()
        {
            try
            {
                if (File.Exists(AppPaths.AutoShow)) return Load(AppPaths.AutoShow);
                if (File.Exists(AppPaths.OldAutoShow)) return Load(AppPaths.OldAutoShow);
            }
            catch { }
            return null;
        }

        public static void Normalize(ShowFile s)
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

        public static ShowFile Demo()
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
    }
}
