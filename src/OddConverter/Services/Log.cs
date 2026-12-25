using System.IO;
using System.Text;

namespace OddConverter.Services;

/// <summary>A plain text log per day in the data folder, for finding out what went wrong. Nothing is sent anywhere.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    private static bool _cleaned;

    public static string Folder => Path.Combine(AppPaths.Data, "logs");

    public static void Info(string context, string message) => Write("INFO", context, message, null);
    public static void Warning(string context, string message, Exception? exception = null) => Write("WARN", context, message, exception);
    public static void Error(string context, Exception exception) => Write("ERROR", context, exception.Message, exception);

    public static void Write(string level, string context, string message, Exception? exception)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var text = new StringBuilder().Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] [").Append(level).Append("] ").Append(context).Append(": ").AppendLine(message);
                if (exception is not null)
                    text.AppendLine(exception.ToString());
                File.AppendAllText(Path.Combine(Folder, $"oddconverter-{DateTime.Now:yyyyMMdd}.log"), text.ToString());
                if (_cleaned)
                    return;
                _cleaned = true;
                foreach (var old in Directory.GetFiles(Folder, "oddconverter-*.log").OrderByDescending(name => name).Skip(14))
                    File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A log that can't be written must not stop a conversion.
        }
    }
}
