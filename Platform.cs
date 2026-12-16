using System;
using System.IO;

namespace Beamline
{
    // Which OS we're on, and where Beamline keeps its files. Shared by the Windows and macOS builds.
    public static class Os
    {
        public static readonly bool IsWindows = Path.DirectorySeparatorChar == '\\';
        public static readonly bool IsMac = !IsWindows && Directory.Exists("/System/Library/CoreServices");
    }

    public static class AppPaths
    {
        // Windows: next to the exe (as always). macOS: ~/Library/Application Support/Beamline,
        // because the inside of an .app bundle isn't a place to write files.
        public static readonly string DataDir = MakeDataDir();

        static string MakeDataDir()
        {
            if (Os.IsWindows) return AppDomain.CurrentDomain.BaseDirectory;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string dir = Os.IsMac ? Path.Combine(home, "Library", "Application Support", "Beamline")
                                  : Path.Combine(home, ".config", "beamline");
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        public static string AutoShow { get { return Path.Combine(DataDir, "Beamline.show.xml"); } }
        public static string OldAutoShow { get { return Path.Combine(DataDir, "LumaGrid.show.xml"); } }   // before the rename
        public static string UserFixtures { get { return Path.Combine(DataDir, "fixtures.xml"); } }
    }
}
