using System.Windows;
using Xunit;

namespace OddConverter.Desktop.Tests;

/// <summary>Every window opens in the look of both systems, dark and light.</summary>
public class WindowLookTests
{
    public static TheoryData<string, bool, bool> All()
    {
        var all = new TheoryData<string, bool, bool>();
        foreach (var name in (string[])["Main"])
            foreach (var mac in (bool[])[true, false])
                foreach (var dark in (bool[])[true, false])
                    all.Add(name, mac, dark);
        return all;
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Opens(string name, bool mac, bool dark) => AppThread.Run(() =>
    {
        AppThread.UseLook(mac, dark);
        Window window = name switch
        {
            "Main" => new UI.MainWindow(),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        window.Show();
        AppThread.Settle();
        AppThread.Save(window, $"{(mac ? "mac" : "linux")}-{(dark ? "dark" : "light")}-{name}");
        Assert.True(window.IsVisible);
        Assert.InRange(window.ActualWidth, 40, 1920);
        window.Close();
        AppThread.Settle();
    });
}
