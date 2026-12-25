using System.Runtime.ExceptionServices;
using Avalonia.Headless;
using Avalonia.Threading;
using OddSnap;
using OddSnap.Desktop.Tests;
using OddSnap.Services;
using SkiaSharp;
using System.Windows;
using System.Windows.Media;
using OddSnap.Toolkit;

namespace OddConverter.Desktop.Tests;

/// <summary>The one thread that all windows of a program live on. They are only in memory. After OddSnap's AppThread.</summary>
internal static class AppThread
{
    private static readonly System.Collections.Concurrent.BlockingCollection<Action> Work = [];

    public static QuietDesktop Quiet { get; } = new();

    public static string DataFolder { get; } = Directory.CreateTempSubdirectory("oddconverter-look-").FullName;

    static AppThread()
    {
        // Never the settings and the log of the person whose computer this is.
        Services.AppPaths.Override = DataFolder;
        Environment.SetEnvironmentVariable("ODDCONVERTER_SILENT", "1"); // nobody should hear the tests
        var thread = new Thread(() =>
        {
            HostApp.Platform = builder => builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
            OddSnap.Toolkit.Desktop.Current = Quiet;
            HostApp.PopupsStayInside = true;
            HostApp.Start();
            foreach (var work in Work.GetConsumingEnumerable())
                work();
        })
        { IsBackground = true, Name = "Windows" };
        thread.Start();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(DataFolder, true); }
            catch (IOException) { }
        };
    }

    public static void Run(Action test) => Run(test, TimeSpan.FromMinutes(3));

    public static void Run(Action test, TimeSpan most)
    {
        Exception? problem = null;
        using var done = new ManualResetEventSlim();
        Work.Add(() =>
        {
            try { test(); }
            catch (Exception ex) { problem = ex; }
            done.Set();
        });
        if (!done.Wait(most))
            throw new TimeoutException("The window did not finish.");
        if (problem is not null)
            ExceptionDispatchInfo.Throw(problem);
    }

    public static void Settle()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Waits a moment, in which timers can do their work. <see cref="Settle"/> does not get to those.</summary>
    public static void Breathe(int milliseconds)
    {
        var frame = new DispatcherFrame();
        using var end = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, milliseconds, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame);
    }

    /// <summary>Lets the windows work until something is done.</summary>
    public static void WaitFor(Func<bool> done)
    {
        for (var until = DateTime.UtcNow.AddSeconds(60); !done();)
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException("The window did not get ready.");
            Settle();
            Breathe(10);
        }

        Settle();
    }

    /// <summary>The app with its resources, in the look of one of the systems.</summary>
    /// <param name="glass">A Mac has Liquid Glass, if nothing else is said.</param>
    public static void UseLook(bool mac, bool dark, GlassKind? glass = null)
    {
        bool isNew = System.Windows.Application.Current is null || SystemLook.IsMac != mac;
        SystemLook.IsMac = OddSnap.Helpers.HotkeyFormatter.IsMacStyle = mac;
        LocalizationService.ForgetLanguages();
        Quiet.Glass = glass ?? (mac ? GlassKind.Liquid : GlassKind.None);
        Quiet.IsDark = dark;
        OddConverter.UI.TitleBar.HasSidebarToTheEdge = true;
        Quiet.Accent = mac ? System.Drawing.Color.FromArgb(0, 122, 255) : System.Drawing.Color.FromArgb(0x35, 0x84, 0xE4);
        if (isNew)
        {
            var app = new App { OnlyHasResources = true };
            OddSnap.Presentation.Theme.OnSystemThemeChanged();
            App.ApplyFluentControlTheme();
            app.InitializeComponent();
        }

        OddSnap.Presentation.Theme.OnSystemThemeChanged();
        App.ApplyFluentControlTheme();
        Settle();
    }

    /// <summary>What a window looks like now, in this many pixels per unit.</summary>
    public static void Save(Window window, string name, double scale = 1.5)
    {
        Settle();
        if (Environment.GetEnvironmentVariable("ODDCONVERTER_TEST_PICTURES") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        using var picture = Draw(window.Surface!, scale, out _);
        // What the system has behind the glass: here one color, which shows where the glass is.
        using (var canvas = new SKCanvas(picture))
        using (var behind = new SKPaint { Color = SystemLook.IsDark ? new SKColor(0x26, 0x27, 0x2B) : new SKColor(0xEC, 0xEC, 0xEE), BlendMode = SKBlendMode.DstOver })
            canvas.DrawRect(new SKRect(0, 0, picture.Width, picture.Height), behind);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        picture.Encode(file, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>A window or a list as it is drawn. The glass is a hole, for what is behind it.</summary>
    /// <param name="glass">Where that is, in pixels.</param>
    public static SKBitmap Draw(Surface surface, double scale, out List<GlassArea> glass)
    {
        var size = surface.Root.RenderSize;
        var picture = new SKBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), SKColorType.Bgra8888, SKAlphaType.Premul);
        using var drawing = new SKCanvas(picture);
        drawing.Clear(SKColors.Transparent);
        drawing.Scale((float)(scale / surface.Scale));
        glass = Glass.Collect(() => surface.Draw(drawing));
        return picture;
    }
}
