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
