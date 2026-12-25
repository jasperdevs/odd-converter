using System.Diagnostics;
using System.Text;
using OddConverter.Engine;

return CommandLine.Run(args, AskAppAsync);

// The right-click menu, updates and windows belong to the app, which is beside this program.
static async Task<(int, string)> AskAppAsync(string[] question, CancellationToken stop)
{
    string app = Path.Combine(AppContext.BaseDirectory, "OddConverter.exe");
    if (!File.Exists(app))
        return (1, "This needs the app, and it is not here.");
    var info = new ProcessStartInfo(app, ["--command", .. question]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
    using var process = Process.Start(info)!;
    string text = await process.StandardOutput.ReadToEndAsync(stop);
    await process.WaitForExitAsync(stop);
    return (process.ExitCode, text);
}
