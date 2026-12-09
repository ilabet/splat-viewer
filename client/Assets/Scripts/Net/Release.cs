// Splat Viewer release identity. BuildAndroid rewrites Version and VersionId on every build so each
// release reports its own viewer identifier (Policy on Third-Party Viewers 1.b and 2.c.ii).
namespace SplatViewer.Net
{
    public static class Release
    {
        public const string Channel = "Splat Viewer";
        public const string Version = "1.0.0";
        public const string VersionId = "splatviewer-android-0001";
        public const string Support = "support@socialsplat.online";
        public const string Disclaimer = "This software is not provided or supported by Linden Lab, the makers of Second Life.";
    }
}
