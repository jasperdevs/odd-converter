using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OddConverter.Services;
using OddConverter.WindowTests;
using OddSnap;
using Xunit;
using Theme = OddSnap.Presentation.Theme;

namespace OddConverter.Windows.Tests;

public class WindowLookTests
{
    internal static readonly Lazy<Dispatcher> Windows = new(() =>
    {
        // Never the settings and the log of the person whose computer this is.
        AppPaths.Override = Directory.CreateTempSubdirectory("oddconverter-look-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(AppPaths.Override, true); } catch (IOException) { } };
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            Assembly.SetEntryAssembly(typeof(App).Assembly); // its pictures and styles are looked for there
            new App { OnlyHasResources = true, ShutdownMode = ShutdownMode.OnExplicitShutdown }.InitializeComponent();
            dispatcher.BeginInvoke(ready.Set);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    });

    public static TheoryData<string, bool> All()
    {
        var all = new TheoryData<string, bool>();
        foreach (var name in Scenes.Names)
            foreach (var dark in (bool[])[true, false])
                all.Add(name, dark);
        return all;
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Opens(string name, bool dark)
    {
        Exception? problem = null;
        Windows.Value.Invoke(() =>
        {
            try
            {
                Show(name, dark);
            }
            catch (Exception ex)
            {
                problem = ex;
            }
        });
        if (problem is not null)
            ExceptionDispatchInfo.Throw(problem);
    }

    private static void Show(string name, bool dark)
    {
        SetTheme(dark);
        var window = Scenes.Open(name, WaitFor);
        WaitFor(() => window.IsLoaded);
        Pump(300);
        if (Environment.GetEnvironmentVariable("ODDCONVERTER_TEST_PICTURES") is { Length: > 0 } folder)
            Save(window, Path.Combine(folder, $"windows-{(dark ? "dark" : "light")}-{name}.png"), 1.5);
        Assert.True(window.IsVisible);
        window.Close();
        Pump(20);
    }

    /// <summary>What Windows is set to does not matter here.</summary>
    internal static void SetTheme(bool dark)
    {
        typeof(Theme).GetProperty(nameof(Theme.IsDark))!.SetValue(null, dark);
        Theme.ApplyTo(Application.Current.Resources);
        typeof(App).GetMethod("ApplyFluentControlTheme", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
    }

    internal static void Save(Window window, string path, double scale) =>
        Save((FrameworkElement)VisualTreeHelper.GetChild(window, 0), window.Background, new Size(window.ActualWidth, window.ActualHeight), path, scale);

    internal static void Save(FrameworkElement what, Brush? paper, Size size, string path, double scale)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var behind = new DrawingVisual();
        using (var pen = behind.RenderOpen())
            pen.DrawRectangle(paper, null, new Rect(size));
        picture.Render(behind);
        picture.Render(what);
        var file = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var stream = File.Create(path);
        file.Save(stream);
    }

    internal static void WaitFor(Func<bool> done)
    {
        for (var until = DateTime.UtcNow.AddSeconds(60); !done();)
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException("The window did not get ready.");
            Pump(20);
        }
    }

    internal static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}

public sealed class WindowsColorTests
{
    [Fact]
    public void The_accent_color_is_that_of_Windows()
    {
        var color = new global::Windows.UI.ViewManagement.UISettings().GetColorValue(global::Windows.UI.ViewManagement.UIColorType.Accent);
        Assert.Equal(255, color.A);
        // The same color, as Windows keeps it: the fourth of eight, red first.
        if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette", null) is byte[] { Length: 32 } palette)
            Assert.Equal((palette[12], palette[13], palette[14]), (color.R, color.G, color.B));
    }
}
