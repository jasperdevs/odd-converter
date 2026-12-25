using OddConverter.WindowTests;
using OddSnap.Toolkit;
using Xunit;

namespace OddConverter.Desktop.Tests;

/// <summary>Every window opens in the look of both systems, dark and light.</summary>
public class WindowLookTests
{
    public static TheoryData<string, bool, bool> All()
    {
        var all = new TheoryData<string, bool, bool>();
        foreach (var name in Scenes.Names)
            foreach (var mac in (bool[])[true, false])
                foreach (var dark in (bool[])[true, false])
                    all.Add(name, mac, dark);
        return all;
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Opens(string name, bool mac, bool dark) => Open(name, mac, dark, mac ? GlassKind.Liquid : GlassKind.None, mac ? "mac" : "linux");

    [Theory]
    [InlineData("Files")]
    [InlineData("Settings")]
    public void Opens_on_a_Mac_before_macOS_26(string name) => Open(name, mac: true, dark: false, GlassKind.Blurred, "mac15");

    private static void Open(string name, bool mac, bool dark, GlassKind glass, string look) => AppThread.Run(() =>
    {
        AppThread.UseLook(mac, dark, glass);
        var window = Scenes.Open(name, AppThread.WaitFor);
        AppThread.Settle();
        AppThread.Save(window, $"{look}-{(dark ? "dark" : "light")}-{name}");
        Assert.True(window.IsVisible);
        Assert.InRange(window.ActualWidth, 40, 1920);
        window.Close();
        AppThread.Settle();
    });
}
