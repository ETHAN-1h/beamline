using System.Reflection;

[assembly: AssemblyTitle("LumaGrid")]
[assembly: AssemblyProduct("LumaGrid")]
[assembly: AssemblyDescription("Lighting control: fixtures + LED pixel matrix")]
[assembly: AssemblyVersion(LumaGrid.AppInfo.Version + ".0")]
[assembly: AssemblyFileVersion(LumaGrid.AppInfo.Version + ".0")]

namespace LumaGrid
{
    public static class AppInfo
    {
        // Bump this for every release (MAJOR.MINOR.PATCH) and add a CHANGELOG.md entry.
        public const string Version = "0.2.0";
    }
}
