// What OddSnap's shared files expect from the rest of OddSnap, and OddConverter has in its own way.
// docs-internal/SHARED-CODE.md lists them.

namespace OddSnap.Models
{
    /// <summary>The corner of the screen where OddSnap's previews appear. PopupWindowHelper names it.</summary>
    public enum ToastPosition { Right, Left, TopLeft, TopRight }

    /// <summary>UiScale reads its limits from OddSnap's settings.</summary>
    internal static class AppSettings
    {
        public const double DefaultUiScale = 1.0, MinUiScale = 0.8, MaxUiScale = 1.4;

        public static double NormalizeUiScale(double scale) =>
            Math.Clamp(double.IsFinite(scale) ? scale : DefaultUiScale, MinUiScale, MaxUiScale);
    }
}

namespace OddSnap.UI
{
    /// <summary>OddSnap keeps its windows out of its own screenshots. OddConverter takes none.</summary>
    internal static class OddSnapUiCaptureVisibility
    {
        public static void Track(System.Windows.Window window) { }
    }
}

namespace OddSnap.Services
{
    /// <summary>The log that the shared files write to: OddConverter's own.</summary>
    public static class AppDiagnostics
    {
        public static void LogInfo(string context, string message) => OddConverter.Services.Log.Write("INFO", context, message, null);
        public static void LogWarning(string context, string message, Exception? exception = null) => OddConverter.Services.Log.Write("WARN", context, message, exception);
        public static void LogError(string context, Exception exception, string? message = null) => OddConverter.Services.Log.Write("ERROR", context, message ?? exception.Message, exception);
    }
}
