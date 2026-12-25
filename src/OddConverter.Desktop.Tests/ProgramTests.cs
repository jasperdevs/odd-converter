using System.Diagnostics;
using Xunit;

namespace OddConverter.Desktop.Tests;

/// <summary>Starts the program itself, as the oddconverter of Linux and macOS does. Nothing of a window is there then.</summary>
public class ProgramTests
{
    [Fact]
    public async Task Works_in_a_terminal_without_a_screen()
    {
        string folder = Directory.CreateTempSubdirectory("oddconverter-tests-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "table.csv"), "a,b\n1,2\n", TestContext.Current.CancellationToken);
            Assert.Equal((0, ""), await Run(folder, "settings", "language", "ar")); // read from the right, which a window tells the system
            Assert.Equal((0, "ar"), await Run(folder, "settings", "language"));
            Assert.Equal(0, (await Run(folder, "table.csv", "--to", "json")).Code);
            Assert.Contains("\"a\"", await File.ReadAllTextAsync(Path.Combine(folder, "table.json"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.NotEqual(0, (await Run(folder, "nothing.png")).Code);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<(int Code, string Text)> Run(string folder, params string[] args)
    {
        string program = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "OddConverter.exe" : "OddConverter");
        var info = new ProcessStartInfo(program, ["--cli", .. args]) { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment["ODDCONVERTER_DATA"] = Path.Combine(folder, "data");
        info.Environment.Remove("DISPLAY");
        info.Environment.Remove("WAYLAND_DISPLAY");
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var problems = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string text = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Unhandled", await problems, StringComparison.Ordinal);
        return (process.ExitCode, text.Trim());
    }
}
