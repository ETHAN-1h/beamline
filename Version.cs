using System.Reflection;

[assembly: AssemblyTitle("Beamline")]
[assembly: AssemblyProduct("Beamline")]
[assembly: AssemblyDescription("Lighting control: fixtures + LED pixel matrix")]
[assembly: AssemblyInformationalVersion(Beamline.AppInfo.Version + "-" + Beamline.AppInfo.Channel)]
[assembly: AssemblyVersion(Beamline.AppInfo.Version + ".0")]
[assembly: AssemblyFileVersion(Beamline.AppInfo.Version + ".0")]

namespace Beamline
{
    public static class AppInfo
    {
        // Bump this for every release (MAJOR.MINOR.PATCH) and add a CHANGELOG.md entry.
        public const string Version = "0.4.0";
        public const string Channel = "beta";   // "" for a stable release
        public static string Display { get { return Version + (Channel.Length > 0 ? " " + Channel : ""); } }
    }
}
