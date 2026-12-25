using ImageMagick;
using ImageMagick.Drawing;
using OddConverter.Engine;

// The files are made once, and all tests use them at the same time.
[assembly: AssemblyFixture(typeof(OddConverter.Tests.Samples))]

namespace OddConverter.Tests;

/// <summary>Files to convert. They are made here, small and with everything that tends to go wrong.</summary>
public sealed class Samples : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("oddconverter-tests-").FullName;

    public Samples()
    {
        if (!Ffmpeg.IsReady)
        {
            Part.Folder = Path.Combine(Path.GetTempPath(), "oddconverter-tests-ffmpeg");
            Ffmpeg.Part.GetAsync(null, CancellationToken.None).GetAwaiter().GetResult(); // checks its SHA-256 too
        }

        Pictures();
        Films();
        Texts();
    }

    public string this[string name] => Path.Combine(Folder, name);

    /// <summary>A new empty folder.</summary>
    public string Empty() => Directory.CreateDirectory(this["out-" + Guid.NewGuid().ToString("N")]).FullName;

    /// <summary>Converts one file into an empty folder.</summary>
    public Job Convert(string name, Format target, Options? options = null)
    {
        var job = new Job(Source.Open(this[name]), target, (options ?? new Options()) with { Folder = options?.Folder ?? Empty() });
        Conversion.RunAsync([job]).GetAwaiter().GetResult();
        return job;
    }

    private void Pictures()
    {
        // Red in the upper left corner and green in the lower right one, to see which way is up.
        using var photo = new MagickImage("gradient:#204080-#f0c060", 160, 120);
        new Drawables().FillColor(MagickColors.Red).Rectangle(0, 0, 39, 29).FillColor(MagickColors.Lime).Rectangle(120, 90, 159, 119).Draw(photo);
        photo.Quality = 95;
        photo.SetProfile(ColorProfiles.AdobeRGB1998);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCamera");
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(52), new Rational(31), new Rational(12)]);
        exif.SetValue(ExifTag.GPSLongitudeRef, "E");
        exif.SetValue(ExifTag.GPSLongitude, [new Rational(13), new Rational(24), new Rational(18)]);
        photo.SetProfile(exif);
        photo.Write(this["photo.jpg"]);

        using (var turned = photo.Clone())
        {
            turned.Rotate(-90);
            var note = turned.GetExifProfile()!;
            note.SetValue(ExifTag.Orientation, (ushort)6);
            turned.SetProfile(note);
            turned.Orientation = Orientation.RightTop;
            turned.Write(this["turned.jpg"]);
        }

        using (var print = photo.Clone())
        {
            print.TransformColorSpace(ColorProfiles.AdobeRGB1998, ColorProfiles.USWebCoatedSWOP);
            print.Write(this["print.jpg"]);
        }

        using var clear = new MagickImage(MagickColors.Transparent, 160, 120);
        new Drawables().FillColor(MagickColors.OrangeRed).Circle(80, 60, 80, 20).Draw(clear);
        foreach (var name in (string[])["clear.png", "clear.webp", "clear.avif", "clear.jxl", "clear.gif", "clear.tif", "clear.ico", "clear.psd", "clear.tga", "clear.jp2", "clear.qoi", "clear.dds", "clear.bmp"])
            clear.Write(this[name]);

        using (var pages = new MagickImageCollection([photo.Clone(), clear.Clone()]))
            pages.Write(this["pages.tif"]);
        using (var moving = new MagickImageCollection())
        {
            for (int i = 0; i < 6; i++)
            {
                var frame = new MagickImage(MagickColors.Transparent, 120, 80) { AnimationDelay = i == 2 ? 50u : 10u, GifDisposeMethod = GifDisposeMethod.Background };
                new Drawables().FillColor(MagickColors.OrangeRed).Circle(20 + i * 15, 40, 20 + i * 15, 25).Draw(frame);
                moving.Add(frame);
            }

            moving.Write(this["moving.gif"]);
            moving.Write(this["moving.webp"]);
        }

        Ffmpeg.Run(["-i", this["moving.gif"], "-plays", "0", "-f", "apng", this["moving.png"]], null, default);
        File.WriteAllText(this["drawing.svg"], """<svg xmlns="http://www.w3.org/2000/svg" width="24" height="12"><rect width="12" height="12" fill="#e4570f"/></svg>""");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "files", "photo.heic"), this["phone.heic"]);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "files", "rotated.heic"), this["phone-turned.heic"]);
        File.Copy(this["phone.heic"], this["really-heic.jpg"]);
    }

    private void Films()
    {
        string[] picture = ["-f", "lavfi", "-i", "testsrc2=s=320x180:r=30:d=2"], sound = ["-f", "lavfi", "-i", "sine=440:d=2:r=48000"];
        void Make(string name, params string[] how) => Ffmpeg.Run([.. picture, .. sound, .. how, "file:" + this[name]], null, default);
        string[] ordinary = ["-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-c:a", "aac"];
        File.WriteAllText(this["words.srt"], "1\n00:00:00,000 --> 00:00:01,500\nHällo <i>you</i>\n");
        Make("film.mp4", [.. ordinary, "-metadata", "title=Holiday", "-metadata", "location=+52.5200+013.4050/", "-movflags", "+faststart"]);
        Make("large.mkv", ["-c:v", "libx264", "-preset", "veryfast", "-crf", "1", "-pix_fmt", "yuv420p", "-c:a", "flac"]);
        Make("film.webm", [.. Ffmpeg.Has("libvpx-vp9") ? ["-c:v", "libvpx-vp9", "-cpu-used", "8", "-deadline", "realtime"] : (string[])["-c:v", "libsvtav1", "-preset", "12", "-pix_fmt", "yuv420p"], "-c:a", "libopus"]);
        Make("film.avi", "-c:v", "mpeg4", "-q:v", "3", "-c:a", "libmp3lame");
        Make("film.wmv", "-c:v", "wmv2", "-c:a", "wmav2");
        Make("film.mpg", "-c:v", "mpeg2video", "-q:v", "3", "-c:a", "mp2");
        Make("film.mts", [.. ordinary, "-f", "mpegts"]);
        Make("film.flv", "-c:v", "flv1", "-c:a", "libmp3lame", "-ar", "44100");
        Ffmpeg.Run([.. picture, .. sound, "-i", this["words.srt"], .. ordinary, "-c:s", "srt", this["words.mkv"]], null, default);
        Ffmpeg.Run([.. picture, .. sound, "-vf", "format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error", "-tag:v", "hvc1", "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-c:a", "aac", this["hdr.mov"]], null, default);
        Ffmpeg.Run(["-display_rotation", "90", "-i", this["film.mp4"], "-c", "copy", this["turned.mov"]], null, default);

        Ffmpeg.Run([.. sound, "-metadata", "title=Tön", "-metadata", "artist=Someone", this["song.wav"]], null, default);
        Ffmpeg.Run([.. sound, "-i", this["photo.jpg"], "-map", "0", "-map", "1", "-c:a", "libmp3lame", "-b:a", "128k", "-c:v", "copy", "-disposition:v", "attached_pic", "-metadata", "title=Tön", "-id3v2_version", "3", this["song.mp3"]], null, default);
        Ffmpeg.Run([.. sound, "-c:a", "aac", this["song.m4a"]], null, default);
        Ffmpeg.Run([.. sound, "-c:a", "flac", this["song.flac"]], null, default);
        Ffmpeg.Run([.. sound, "-c:a", "libvorbis", this["song.ogg"]], null, default);
        Ffmpeg.Run([.. sound, "-c:a", "libopus", this["song.opus"]], null, default);
        Ffmpeg.Run([.. sound, "-c:a", "wmav2", this["song.wma"]], null, default);
        Ffmpeg.Run([.. sound, this["song.aiff"]], null, default);
        Ffmpeg.Run(["-i", this["words.srt"], this["words.vtt"]], null, default);
        Ffmpeg.Run(["-i", this["words.srt"], this["words.ass"]], null, default);
    }

    private void Texts()
    {
        File.WriteAllText(this["people.csv"], "Name;Zip;Price;Day\r\nMüller;01234;12.5;2026-01-31\r\n\"a;\"\"b\"\"\";12345678901234567890;-3;\r\n");
        File.WriteAllText(this["people.tsv"], "a\tb\n1\t2\n");
        File.WriteAllText(this["list.json"], """[{"a":1,"b":{"c":"x"}},{"a":2.50,"d":[1,2]}]""");
        File.WriteAllText(this["settings.json"], """{"name":"x","port":8080,"on":true,"list":[1,2],"inner":{"no":"no","version":"1.10"},"many":[{"id":1},{"id":2}]}""");
        File.WriteAllText(this["settings.yaml"], "name: x\nno: no\nport: 8080\nversion: \"1.10\"\nbase: &b {q: 1}\nmore:\n  <<: *b\n  r: 2\n");
        File.WriteAllText(this["settings.toml"], "name = \"x\"\nday = 2026-01-31\n[inner]\nport = 8080\n");
        File.WriteAllText(this["page.md"], "# Hello\n\n| a | b |\n|---|---|\n| 1 | 2 |\n");
        // What the engine makes itself is the source for the way back.
        File.Copy(Make("people.csv", Formats.Xlsx), this["people.xlsx"]);
        var pages = new[] { "photo.jpg", "turned.jpg", "clear.png" }.Select(name => new Job(Source.Open(this[name]), Formats.Pdf, new Options { Folder = Empty() })).ToList();
        pages = [.. pages.Select(job => new Job(job.Source, job.Target, pages[0].Options))];
        Conversion.RunAsync(pages).GetAwaiter().GetResult();
        File.Copy(pages[0].Files.Single(), this["pages.pdf"]);

        string Make(string name, Format target)
        {
            var job = Convert(name, target);
            return job.State == State.Done ? job.Files.Single() : throw new InvalidOperationException($"{name}: {job.Message}", job.Problem);
        }
    }

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
