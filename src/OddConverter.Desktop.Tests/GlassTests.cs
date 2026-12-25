using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using OddConverter.WindowTests;
using OddSnap.Toolkit;
using SkiaSharp;
using Xunit;

namespace OddConverter.Desktop.Tests;

/// <summary>On a Mac the top of the window, the menu of the settings and the messages are the glass of the system. Elsewhere nothing is.</summary>
public partial class GlassTests
{
    private static List<GlassArea> GlassOf(string scene)
    {
        var window = Scenes.Open(scene, AppThread.WaitFor);
        AppThread.Settle();
        using var picture = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(picture);
        var found = Glass.Collect(() => window.Surface!.Draw(canvas));
        window.Close();
        AppThread.Settle();
        return found;
    }

    [Theory]
    [InlineData(true, GlassKind.Liquid)]
    [InlineData(true, GlassKind.Blurred)]
    [InlineData(false, GlassKind.None)]
    public void Only_the_edges_are_glass(bool mac, GlassKind kind) => AppThread.Run(() =>
    {
        AppThread.UseLook(mac, dark: true, kind);
        try
        {
            string[] scenes = ["Files", "Done", "Settings", "Message", "WhatsNew"];
            var found = scenes.Select(GlassOf).ToList();
            if (!mac)
            {
                Assert.All(found, Assert.Empty);
                return;
            }

            Assert.Equal([GlassUse.Sidebar, GlassUse.Sidebar, GlassUse.Sidebar, GlassUse.Panel, GlassUse.Panel], found.Select(areas => Assert.Single(areas).Use));
            // From one side to the other, and above the files.
            var top = found[0][0].Bounds;
            Assert.Equal((0, 0, 760), (top.Left, top.Top, top.Right));
            Assert.InRange(top.Height, 32, 60);
            Assert.InRange(found[2][0].Bounds.Right, 200, 240);
        }
        finally
        {
            AppThread.UseLook(mac: false, dark: false);
        }
    });

    [Fact]
    public void Every_button_has_its_icon_on_all_systems()
    {
        string root = Path.GetFullPath(Path.Combine(Here(), "../../.."));
        using var icons = SKTypeface.FromFile(Path.Combine(root, "external/odd-snap/src/OddSnap.Toolkit/Fonts/Icons.ttf"));
        var used = Directory.GetFiles(Path.Combine(root, "src/OddConverter/UI"), "*.cs").SelectMany(file => IconOfButton().Matches(File.ReadAllText(file))).Select(match => Convert.ToInt32(match.Groups[1].Value, 16)).Distinct().ToList();
        Assert.InRange(used.Count, 8, 100);
        Assert.All(used, icon => Assert.True(icons.GetGlyph(icon) != 0, $"{icon:X}"));
    }

    private static string Here([CallerFilePath] string path = "") => path;

    [GeneratedRegex(@"(?:IconButton|Glyph)\('\\u(\w{4})'")]
    private static partial Regex IconOfButton();
}
