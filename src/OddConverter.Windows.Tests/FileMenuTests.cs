using Microsoft.Win32;
using OddConverter.Services;
using Xunit;

namespace OddConverter.Windows.Tests;

public class FileMenuTests
{
    /// <summary>In a key of its own that Explorer doesn't read, and only on Actions, so nobody's registry is touched.</summary>
    [Fact]
    public void Comes_and_goes()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "Only on Actions.");
        FileMenu.Root = @"Software\OddConverter test";
        try
        {
            Assert.False(FileMenu.IsOn);
            Assert.True(FileMenu.TrySet(true));
            Assert.True(FileMenu.IsOn);
            using (var key = Registry.CurrentUser.OpenSubKey(FileMenu.Root + @"\SystemFileAssociations\.heic\shell\OddConverter\command"))
                Assert.EndsWith("\"%1\"", (string)key!.GetValue(null)!);
            Assert.True(FileMenu.TrySet(false));
            Assert.False(FileMenu.IsOn);
            Assert.True(FileMenu.TrySet(false));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(FileMenu.Root, throwOnMissingSubKey: false);
            FileMenu.Root = null;
        }
    }

    [Fact]
    public void The_command_for_terminals_comes_and_goes()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "Only on Actions.");
        static string Read() => Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
        string before = Read();
        Assert.False(TerminalCommand.IsOn);
        Assert.True(TerminalCommand.TrySet(true));
        Assert.True(TerminalCommand.IsOn);
        Assert.NotEqual(before, Read());
        Assert.True(TerminalCommand.TrySet(false));
        Assert.False(TerminalCommand.IsOn);
        Assert.Equal(before.TrimEnd(';'), Read().TrimEnd(';'));
    }
}
