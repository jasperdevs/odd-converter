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

    /// <summary>The PATH of people is long, and has things like %USERPROFILE% in it that must stay as they are.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(@"%USERPROFILE%\bin;C:\Tools;")]
    [InlineData(@"C:\Tools;%LOCALAPPDATA%\Programs")]
    public void The_command_for_terminals_comes_and_goes(string? path)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "Only on Actions.");
        TerminalCommand.Root = @"Software\OddConverter test path";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(TerminalCommand.Root);
            string? Read() => (string?)key.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (path is not null)
                key.SetValue("Path", path, RegistryValueKind.ExpandString);
            Assert.False(TerminalCommand.IsOn);
            Assert.True(TerminalCommand.TrySet(true));
            Assert.True(TerminalCommand.TrySet(true));
            Assert.True(TerminalCommand.IsOn);
            Assert.Equal((path is null ? "" : path.TrimEnd(';') + ";") + TerminalCommand.Folder, Read());
            Assert.Equal(RegistryValueKind.ExpandString, key.GetValueKind("Path"));
            Assert.True(TerminalCommand.TrySet(false));
            Assert.False(TerminalCommand.IsOn);
            Assert.Equal(path?.TrimEnd(';'), Read());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(TerminalCommand.Root, throwOnMissingSubKey: false);
            TerminalCommand.Root = null;
        }
    }
}
