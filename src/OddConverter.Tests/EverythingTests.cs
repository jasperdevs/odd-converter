using ImageMagick;
using OddConverter.Engine;

namespace OddConverter.Tests;

/// <summary>Everything that the app offers has to work, for every kind of file.</summary>
public sealed class EverythingTests(Samples samples, ITestOutputHelper output)
{
    private static readonly string[] Pictures = ["photo.jpg", "turned.jpg", "print.jpg", "clear.png", "clear.webp", "clear.avif", "clear.jxl", "clear.gif", "clear.tif", "clear.ico", "clear.psd", "clear.tga", "clear.jp2", "clear.qoi", "clear.dds", "clear.bmp", "drawing.svg", "phone.heic", "really-heic.jpg"];

    [Fact]
    public void Pictures_become_everything_they_offer() => Check(Pictures);

    [Fact]
    public void Moving_pictures_become_everything_they_offer() => Check(["moving.gif", "moving.webp", "moving.png"]);

    [Fact]
    public void Videos_become_everything_they_offer() => Check(["film.mp4", "film.webm", "film.avi", "film.wmv", "film.mpg", "film.mts", "film.flv", "words.mkv", "hdr.mov"]);

    [Fact]
    public void Sound_becomes_everything_it_offers() => Check(["song.wav", "song.mp3", "song.m4a", "song.flac", "song.ogg", "song.opus", "song.wma", "song.aiff"]);

    [Fact]
    public void Documents_become_everything_they_offer() => Check(["pages.pdf", "page.md", "people.csv", "people.tsv", "people.xlsx", "list.json", "settings.json", "settings.yaml", "settings.toml", "words.srt", "words.vtt", "words.ass"]);

    private void Check(string[] names)
    {
        var jobs = new List<Job>();
        foreach (var name in names)
        {
            var source = Source.Open(samples[name]);
            var targets = Formats.TargetsOf(source);
            Assert.NotEmpty(targets);
            jobs.AddRange(targets.Select(target => new Job(source, target, new Options { Folder = samples.Empty(), OnePdf = false })).Where(job => !job.NeedsPandoc || DocumentTests.HasPandoc));
        }

        Conversion.RunAsync(jobs).GetAwaiter().GetResult();
        var wrong = jobs.Select(job => (job, problem: Problem(job))).Where(one => one.problem is not null).Select(one => $"{one.job.Source.Name} to {one.job.Target}: {one.problem}").ToList();
        output.WriteLine($"{jobs.Count} conversions");
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    private static string? Problem(Job job)
    {
        if (job.State == State.Skipped)
            return job.Source.Format == job.Target ? null : "skipped";
        // There is no text in a PDF of photos, and that is what it has to say.
        if (job.Source.Format == Formats.Pdf && job.Target == Formats.Text)
            return job.State == State.Failed && job.Problem is ConversionException ? null : "no reason";
        if (job.State != State.Done)
            return $"{job.State}: {job.Message} {job.Problem?.Message}";
        foreach (var file in job.Files)
        {
            var made = Source.Open(file);
            if (made.Format != job.Target)
                return $"is a {made.Format}";
            if (made.IsAnimated != (job.Source.IsAnimated && job.Target.Id is "gif" or "webp") && job.Source.Format.Kind == Kind.Picture)
                return made.IsAnimated ? "moves" : "does not move anymore";
            if (job.Source.Format.Kind == Kind.Picture && job.Target.Kind == Kind.Picture)
            {
                using var picture = new MagickImage(file);
                if (picture.Width < 16)
                    return "too small";
            }
        }

        string folder = Path.GetDirectoryName(job.Files[0])!;
        return Directory.GetFileSystemEntries(job.Options.Folder!, ".oddconverter-*").Length > 0 ? "left something behind" : folder.Length == 0 ? "nowhere" : null;
    }
}
