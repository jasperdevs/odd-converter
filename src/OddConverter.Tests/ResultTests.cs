using System.Text.Json;
using System.Text.Json.Nodes;
using ImageMagick;
using OddConverter.Engine;

namespace OddConverter.Tests;

/// <summary>Results that look right at first, and must be right: nothing is lost or changed in silence.</summary>
[Collection("Settings")]
public sealed class ResultTests(Samples samples)
{
    private string Text(string name, string text)
    {
        string path = Path.Combine(samples.Empty(), name);
        File.WriteAllText(path, text);
        return path;
    }

    private Job Convert(string path, Format target, Options? options = null)
    {
        var job = new Job(Source.Open(path), target, (options ?? new Options()) with { Folder = samples.Empty() });
        Conversion.RunAsync([job]).GetAwaiter().GetResult();
        return job;
    }

    private Job Done(string path, Format target, Options? options = null)
    {
        var job = Convert(path, target, options);
        Assert.True(job.State == State.Done, job.Message?.ToString());
        return job;
    }

    // Tables

    [Fact]
    public void Text_that_looks_like_a_number_stays_text()
    {
        const string list = """[{"zip":"10115","ean":"4006381333931","flag":"true","many":4006381333931,"few":7}]""";
        string excel = Done(Text("list.json", list), Formats.Xlsx).Files[0];
        string again = File.ReadAllText(Done(excel, Formats.Json).Files[0]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(list), JsonNode.Parse(again)), again);
    }

    [Fact]
    public void An_old_excel_file_loses_its_formulas_and_that_is_said()
    {
        string excel = Done(Text("table.csv", "a,b\n1,2\n"), Formats.Xlsx).Files[0], old = Path.Combine(samples.Empty(), "old.xls");
        File.Copy(excel, old);
        Assert.True(Done(old, Formats.Xlsx).Message!.IsLoss);
        Assert.Null(Done(old, Formats.Csv).Message);
    }

    [Fact]
    public void A_table_of_one_row_or_none_says_so()
    {
        Assert.True(Done(Text("one.csv", "Alice,30,Berlin\n"), Formats.Json).Message!.IsLoss);
        foreach (var nothing in new[] { "[[],[]]", "[{},{}]", "[]" })
            Assert.Equal((State.Failed, "The table is empty."), (Convert(Text("nothing.json", nothing), Formats.Xlsx) is var job ? job.State : default, job.Message!.ToString()));
    }

    [Fact]
    public void Json_that_is_not_quite_right_has_a_reason()
    {
        var twice = Done(Text("twice.json", """{"a":1,"b":2,"a":3}"""), Formats.Yaml);
        Assert.True(twice.Message!.IsLoss);
        Assert.Equal("a: 3\nb: 2\n", File.ReadAllText(twice.Files[0]));
        Assert.Equal(Problems.Damaged, Convert(Text("half.json", "[\"\\ud800\"]"), Formats.Yaml).Message);
    }

    [Fact]
    public void Many_columns_of_the_same_name_are_no_problem()
    {
        string names = string.Join(',', Enumerable.Repeat("a", 16_000));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string made = File.ReadAllText(Done(Text("many.csv", names + "\n" + names.Replace('a', '1')), Formats.Json).Files[0]);
        Assert.Contains("\"a16000\": 1", made, StringComparison.Ordinal);
        Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
    }

    // Pictures

    [Theory]
    [InlineData("II")]
    [InlineData("MM")]
    public void A_tiff_keeps_camera_and_place(string order)
    {
        string tiff = Done(samples["photo.jpg"], Formats.Tiff).Files[0];
        if (order == "MM")
        {
            // As programs on old Macs write it: the bytes the other way around.
            using var other = new MagickImage(tiff);
            other.RemoveProfile("exif");
            other.Settings.SetDefine(MagickFormat.Tiff, "endian", "msb");
            var bytes = TiffDetails.Add(other.ToByteArray(MagickFormat.Tiff), new MagickImage(samples["photo.jpg"]).GetExifProfile()!.ToByteArray()!);
            Assert.Equal((byte)'M', bytes[0]);
            File.WriteAllBytes(tiff, bytes);
        }

        using (var made = new MagickImage())
        {
            var warnings = new List<string>();
            made.Warning += (_, warning) => warnings.Add(warning.Message);
            made.Read(tiff);
            Assert.Empty(warnings);
            Assert.Equal((160u, 120u), (made.Width, made.Height));
        }

        using var photo = new MagickImage(Done(tiff, Formats.Jpg).Files[0]);
        var details = photo.GetExifProfile()!;
        Assert.Equal("TestCamera", details.GetValue(ExifTag.Make)!.Value);
        Assert.Equal("N", details.GetValue(ExifTag.GPSLatitudeRef)!.Value);
        Assert.Equal([new Rational(13), new Rational(24), new Rational(18)], details.GetValue(ExifTag.GPSLongitude)!.Value);

        using var clean = new MagickImage(Done(tiff, Formats.Jpg, new Options { RemoveLocation = true }).Files[0]);
        Assert.Equal("TestCamera", clean.GetExifProfile()!.GetValue(ExifTag.Make)!.Value);
        Assert.Null(clean.GetExifProfile()!.GetValue(ExifTag.GPSLatitude));
    }

    [Fact]
    public void Details_that_are_damaged_are_left_out()
    {
        var tiff = File.ReadAllBytes(Done(samples["photo.jpg"], Formats.Tiff).Files[0]);
        var random = new Random(7);
        for (int i = 0; i < 3000; i++)
        {
            var broken = tiff[..random.Next(4, tiff.Length + 1)];
            for (int n = 0; n < 4; n++)
                broken[random.Next(2) == 0 ? random.Next(broken.Length) : random.Next(Math.Max(0, broken.Length - 400), broken.Length)] = (byte)random.Next(256);
            _ = TiffDetails.Read(broken);
            _ = TiffDetails.Add(tiff, broken);
            _ = TiffDetails.Add(broken, tiff);
        }
    }

    [Fact]
    public void Jpeg_xl_has_the_right_colors_with_a_rare_profile()
    {
        List<string> wrong = [];
        foreach (var profile in new[] { ColorProfiles.ColorMatchRGB, ColorProfiles.AppleRGB, ColorProfiles.AdobeRGB1998, ColorProfiles.SRGB })
        {
            string png = Path.Combine(samples.Empty(), "color.png");
            using (var picture = new MagickImage(new MagickColor("#C83C28"), 64, 64))
            {
                picture.SetProfile(profile);
                picture.Write(png);
            }

            string back = Done(Done(png, Formats.Jxl).Files[0], Formats.Png).Files[0];
            var (before, after) = (Seen(png), Seen(back));
            if (Enumerable.Range(0, 3).Any(i => Math.Abs(before[i] - after[i]) >= 5 * 257))
                wrong.Add($"{profile.Description}: {string.Join(',', before)} became {string.Join(',', after)}");
        }

        Assert.Empty(wrong);

        static ushort[] Seen(string path)
        {
            using var picture = new MagickImage(path);
            picture.TransformColorSpace(ColorProfiles.SRGB);
            using var pixels = picture.GetPixels();
            return pixels.GetPixel(32, 32).ToArray()[..3];
        }
    }

    [Fact]
    public void Pages_come_in_the_order_people_count()
    {
        string folder = samples.Empty();
        foreach (var name in new[] { "p10", "p2", "p1", "P3", "a", "p02b" })
            File.Copy(samples["photo.jpg"], Path.Combine(folder, name + ".jpg"));
        Directory.CreateDirectory(Path.Combine(folder, "p1"));
        File.Copy(samples["photo.jpg"], Path.Combine(folder, "p1", "z.jpg"));
        var found = Source.Find([folder]).Select(source => Path.GetRelativePath(folder, source.Path).Replace('\\', '/').Replace(".jpg", "", StringComparison.Ordinal)).ToList();
        Assert.Equal(["a", "p1", "p2", "p02b", "P3", "p10"], found.Where(name => !name.Contains('/', StringComparison.Ordinal)));
    }

    [Fact]
    public void A_folder_has_a_name_that_can_be_found_again()
    {
        string path = Path.Combine(samples.Empty(), "two pages .tiff");
        using (var pages = new MagickImageCollection([new MagickImage(MagickColors.Red, 20, 20), new MagickImage(MagickColors.Blue, 20, 20)]))
            pages.Write(path);
        var job = Done(path, Formats.Png);
        Assert.Equal(2, job.Files.Count);
        Assert.All(job.Files, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public async Task Memory_is_shared()
    {
        var room = new Room(100);
        Assert.Equal(60, await room.TakeAsync(60, default));
        using var stopping = new CancellationTokenSource();
        var large = room.TakeAsync(5000, stopping.Token);
        var small = room.TakeAsync(40, default);
        Assert.False(large.IsCompleted || small.IsCompleted); // nobody overtakes
        await stopping.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => large);
        Assert.Equal(40, await small);
        var alone = room.TakeAsync(5000, default);
        room.Give(60);
        Assert.False(alone.IsCompleted);
        room.Give(40);
        Assert.Equal(100, await alone);
        Assert.InRange(Images.MemoryFor(Source.Open(samples["photo.jpg"]), Formats.Avif), 160 * 120 * 30, 160 * 120 * 40 + 100_000);
    }

    // Videos

    [Theory]
    [InlineData(50, 0.02, 0.02, 0.02)]
    [InlineData(33.333, 0.03, 0.03, 0.03)]
    [InlineData(30, 0.033, 0.033, 0.034, 0.033, 0.033, 0.034)]
    [InlineData(10, 0.1, 0.1, 0.4)]
    [InlineData(16, 0.5, 0.5, 3.0)]
    [InlineData(50, 0.03, 0.04, 0.07, 0.5)]
    public void Animations_find_their_rhythm(double rate, params double[] times) => Assert.Equal(rate, Media.RhythmOf(times), 0.01);

    [Fact]
    public void An_animation_is_as_long_as_a_video()
    {
        foreach (uint[] times in new uint[][] { [50, 50, 300], [2, 2, 2, 2, 2, 2, 2, 2, 2, 2], [3, 4, 7, 50] })
        {
            string gif = Path.Combine(samples.Empty(), "moves.gif");
            using (var pictures = new MagickImageCollection())
            {
                for (int i = 0; i < times.Length; i++)
                    pictures.Add(new MagickImage(new MagickColor((ushort)(i * 6000), 0, 30000), 40, 40) { AnimationDelay = times[i], AnimationTicksPerSecond = 100 });
                pictures.Write(gif);
            }

            foreach (var target in new[] { Formats.Mp4, Formats.WebM })
                Assert.Equal(times.Sum(time => time) / 100.0, MediaInfo.Read(Done(gif, target).Files[0], default).Length.TotalSeconds, 0.021);
        }
    }

    [Fact]
    public void What_was_asked_for_is_done_even_if_it_gets_larger()
    {
        string small = Done(samples["large.mkv"], Formats.Mp4, new Options { Quality = Quality.Small }).Files[0];
        Assert.Equal("hevc", MediaInfo.Read(Done(small, Formats.Mp4, new Options { Codec = VideoCodec.H265, Quality = Quality.Best }).Files[0], default).Video!.Codec);
        Done(small, Formats.Mp4, new Options { SoundBitrate = 320 });
        Done(small, Formats.Mp4, new Options { Fps = 10, Quality = Quality.Best });
    }

    // The command line

    [Fact]
    public async Task What_can_not_be_is_said_before_the_work()
    {
        string film = samples["film.avi"], to = samples.Empty();
        var (code, _, errors) = await CommandLineTests.Run(film, "--to", "mov", "--codec", "av1", "-o", to);
        Assert.Equal(2, code);
        Assert.Contains("MOV files can't have av1", errors, StringComparison.Ordinal);
        Assert.Equal(2, (await CommandLineTests.Run(film, "--to", "webm", "--codec", "h264", "-o", to)).Code);

        string made = Path.Combine(to, "made.png");
        File.WriteAllText(made, "mine");
        File.SetAttributes(made, FileAttributes.ReadOnly);
        (code, _, errors) = await CommandLineTests.Run(samples["photo.jpg"], "-o", made, "--yes");
        File.SetAttributes(made, FileAttributes.Normal);
        Assert.Equal((2, "mine"), (code, File.ReadAllText(made)));
        Assert.Contains("read-only", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Programs_get_exact_answers()
    {
        string folder = samples.Empty();
        File.Copy(samples["photo.jpg"], Path.Combine(folder, "p.jpg"));
        File.Copy(samples["clear.png"], Path.Combine(folder, "p.png"));
        var (_, planned, _) = await CommandLineTests.Run(folder, "--to", "webp", "--dry-run", "--json");
        Assert.Equal(2, planned.Split('\n').Select(line => JsonDocument.Parse(line).RootElement.GetProperty("output").GetString()).Distinct().Count());

        var (code, failed, _) = await CommandLineTests.Run(samples["film.avi"], "--to", "mp4", "--fit", "2KB", "--json", "-o", folder);
        Assert.Equal((1, "cannot-fit"), (code, JsonDocument.Parse(failed).RootElement.GetProperty("error").GetString()));
    }
}
