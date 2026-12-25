using System.Diagnostics;
using System.Globalization;
using System.Text;
using ImageMagick;
using OddConverter.Engine;

namespace OddConverter.Tests;

/// <summary>
/// Notices when something becomes many times slower. The limits have much room, because the computers of GitHub are slow
/// and do other things too. The real numbers are in docs-internal/SPEED.md.
/// </summary>
[Collection("Speed")]
public class SpeedTests(Samples samples)
{
    private void TakesLessThan(double seconds, string name, Format target)
    {
        samples.Convert(name, target); // The first time, much is still loaded.
        double best = double.MaxValue;
        for (int i = 0; i < 3 && best >= seconds; i++)
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal(State.Done, samples.Convert(name, target).State);
            best = Math.Min(best, watch.Elapsed.TotalSeconds);
        }

        Assert.True(best < seconds, $"{name} to {target.Name} took {best:0.0} s");
    }

    [Fact]
    public async Task Nobody_waits_for_an_encoder_that_can_not_be_stopped()
    {
        var stop = TestContext.Current.CancellationToken;
        string folder = Directory.CreateDirectory(samples["unheard"]).FullName, path = Path.Combine(folder, "huge.jpg");
        using (var photo = new MagickImage(MagickColors.Gray, 8000, 6000))
        {
            photo.AddNoise(NoiseType.Gaussian);
            photo.Write(path, MagickFormat.Jpeg);
        }

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var job = new Job(Source.Open(path), Formats.Avif, new Options { Quality = Quality.Best });
        var work = Conversion.RunAsync([job], stop: cancel.Token);
        while (job.State == State.Waiting)
            await Task.Delay(20, stop);
        await Task.Delay(3000, stop); // it reads the picture first
        Assert.SkipWhen(work.IsCompleted, "This computer is too fast for it.");
        var watch = Stopwatch.StartNew();
        await cancel.CancelAsync();
        await work;
        Assert.Equal(State.Stopped, job.State);
        Assert.True(watch.Elapsed.TotalSeconds < 4, $"It took {watch.Elapsed.TotalSeconds:0.0} s");
        int unheard = Conversion.Unheard;
        while (Conversion.Unheard > 0)
            await Task.Delay(100, stop);
        TestContext.Current.TestOutputHelper?.WriteLine($"{unheard} ended by itself after {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal([path], Directory.GetFileSystemEntries(folder));
        Assert.Equal(State.Stopped, job.State);
    }

    [Fact]
    public void A_photo_of_12_megapixels()
    {
        using (var photo = new MagickImage("plasma:fractal", new MagickReadSettings { Width = 4000, Height = 3000 }))
        {
            photo.AddNoise(NoiseType.Gaussian);
            photo.Quality = 92;
            photo.Write(samples["large.jpg"], MagickFormat.Jpeg);
        }

        TakesLessThan(10, "large.jpg", Formats.Png);
        TakesLessThan(8, "large.jpg", Formats.WebP);
    }

    [Fact]
    public void A_table_of_200_000_rows()
    {
        var text = new StringBuilder("Number,Name,Date,Amount\n");
        for (int i = 0; i < 200_000; i++)
            text.Append(CultureInfo.InvariantCulture, $"{i},\"Müller, {i % 97}\",2026-{i % 12 + 1:00}-01,{i % 1000 * 0.25}\n");
        File.WriteAllText(samples["large.csv"], text.ToString());
        TakesLessThan(4, "large.csv", Formats.Xlsx);
        TakesLessThan(4, "large.csv", Formats.Json);
    }
}

/// <summary>By itself, because the other tests use the processor too.</summary>
[CollectionDefinition("Speed", DisableParallelization = true)]
public class Speed;
