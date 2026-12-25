// What OddSnap's Linux and macOS parts expect from the rest of OddSnap. docs-internal/SHARED-CODE.md lists them.

using System.IO;

namespace OddSnap.Services
{
    /// <summary>Where the program is, for the parts of the system that start it again.</summary>
    internal static class UninstallService
    {
        internal static string Program => Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : Environment.ProcessPath ?? "";

        internal static bool IsDevelopmentCopy => Program.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

        /// <summary>KDE lets a program take screenshots when it is asked. OddConverter takes none.</summary>
        public static void LetKdeGivePictures(string type) { }
    }

    internal static class AppStoragePaths
    {
        public static string DataDirectory => OddConverter.Services.AppPaths.Data;
    }

    /// <summary>Programs of the system, by name.</summary>
    internal static class Programs
    {
        private static readonly string[] MoreFolders = ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin", "/snap/bin", "/opt/local/bin"];

        public static IEnumerable<string> Folders => (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Concat(MoreFolders).Distinct();

        public static string? Find(string name) => Folders.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }
}

namespace OddSnap.Helpers
{
    /// <summary>The corners of OddSnap's capture bar, which its Linux part cuts out of a window.</summary>
    internal static class WindowsDockRenderer
    {
        public static int SurfaceRadius => UiChrome.ScaledSurfaceRadius;
    }
}

namespace OddSnap.UI
{
    /// <summary>OddSnap's capture bar. The shared window frame asks whether a window is one; none of OddConverter's is.</summary>
    internal abstract class CaptureToolbarWindow : System.Windows.Window;
}
