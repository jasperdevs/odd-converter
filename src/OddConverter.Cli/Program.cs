using System.Text;
using OddConverter.Engine;

using var stopping = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    // The first one cleans up. Pressing it again ends at once.
    press.Cancel = !stopping.IsCancellationRequested;
    stopping.Cancel();
};
try { Console.OutputEncoding = Encoding.UTF8; }
catch (IOException) { } // no terminal
Unfinished.CleanUp(Path.GetDirectoryName(Ffmpeg.Folder)!);
return await CommandLine.RunAsync(args, Console.Out, Console.Error, !Console.IsOutputRedirected, stopping.Token);
