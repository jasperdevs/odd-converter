using ImageMagick;
using OddConverter.Engine;

namespace OddConverter.Tests;

/// <summary>Cutting, turning, joining, names, and everything around it.</summary>
public sealed class EditTests(Samples samples)
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private Job Make(string name, Format target, Options options)
    {
        var job = samples.Convert(name, target, options);
        Assert.True(job.State == State.Done, $"{name}: {job.Message} {job.Problem}");
        return job;
    }

    private async Task<List<Job>> Together(string[] names, Format target, Func<int, Options, Options>? change = null)
    {
        var options = new Options { Folder = samples.Empty(), Join = true };
        var jobs = names.Select((name, i) => new Job(Source.Open(samples[name]), target, change?.Invoke(i, options) ?? options)).ToList();
        await Conversion.RunAsync(jobs, stop: Stop);
        return jobs;
    }

    private static double Seconds(string path) => Ffmpeg.Measure(path, default).TotalSeconds;

    [Theory]
    [InlineData("83", 83), InlineData("83.5s", 83.5), InlineData("1:23", 83), InlineData("1:02:03.25", 3723.25), InlineData("0:05,5", 5.5)]
    public void Times_are_read_as_people_write_them(string text, double seconds)
    {
        Assert.Equal(seconds, Edit.ParseTime(text)!.Value.TotalSeconds, 0.0001);
        Assert.Equal(seconds, Edit.ParseTime(Edit.Time(TimeSpan.FromSeconds(seconds)))!.Value.TotalSeconds, 0.0001);
    }

    [Theory]
    [InlineData(""), InlineData("a"), InlineData("1:75"), InlineData("-3"), InlineData("1:2:3:4"), InlineData("1.5:20")]
    public void Nonsense_is_no_time(string text) => Assert.Null(Edit.ParseTime(text));

    [Fact]
    public void Round_times_are_written_whole() => Assert.Equal(["0:00", "0:10", "1:00", "10:00", "1:00:00", "0:00.5"], new[] { 0, 10, 60, 600, 3600, 0.5 }.Select(seconds => Edit.Time(TimeSpan.FromSeconds(seconds))));

    [Fact]
    public void Crops_mean_what_they_say()
    {
        Assert.Equal((0, 15, 160, 90), Crop.Parse("16:9")!.Of(160, 120));
        Assert.Equal((20, 0, 120, 120), Crop.Parse("1:1")!.Of(160, 120));
        Assert.Equal((100, 50, 60, 70), Crop.Parse("800x600+100+50")!.Of(160, 120));
        Assert.Equal((40, 0, 80, 60), Crop.Parse("50%x50%+25%+0%")!.Of(160, 120));
        foreach (string text in new[] { "16:9", "800x600+100+50", "50%x50%+25%+0%" })
            Assert.Equal(Crop.Parse(text), Crop.Parse(Crop.Parse(text)!.ToString()));
        foreach (string text in new[] { "", "0:1", "x", "0x5", "200%x50%", "1:1000" })
            Assert.Null(Crop.Parse(text));
        Assert.Throws<ConversionException>(() => Crop.Parse("10x10+500+0")!.Of(160, 120));
    }

    [Fact]
    public void Subtitles_can_become_part_of_the_picture()
    {
        Ffmpeg.Run(["-f", "lavfi", "-i", "color=black:size=320x180:rate=10:duration=6", "-pix_fmt", "yuv420p", samples["dark.mp4"]], null, default);
        Assert.NotNull(samples.Convert("dark.mp4", Formats.Mp4, new Options { DrawSubtitles = true }).Problem);
        File.WriteAllText(samples["dark.srt"], "1\n00:00:03,000 --> 00:00:05,000\nHello, Grüße\n");
        // The words come after three seconds. In a part that begins after two, that is after one.
        foreach (var (options, dark, bright) in new[] { (new Options { DrawSubtitles = true }, 1.0, 4.0), (new Options { DrawSubtitles = true, Edit = new Edit { Start = TimeSpan.FromSeconds(2) } }, 0.5, 2.0) })
        {
            var job = samples.Convert("dark.mp4", Formats.Mp4, options);
            Assert.True(job.State == State.Done, job.Problem?.ToString());
            Assert.True(Light(job.Files[0], dark) < 0.02);
            Assert.True(Light(job.Files[0], bright) > 0.5);
        }

        double Light(string video, double at)
        {
            string picture = samples[$"light-{Guid.NewGuid():N}.png"];
            Ffmpeg.Run(["-ss", Ffmpeg.Number(at), "-i", video, "-frames:v", "1", picture], null, default);
            using var seen = new MagickImage(picture);
            seen.ColorSpace = ColorSpace.Gray;
            return seen.Statistics().Composite().Maximum / Quantum.Max;
        }
    }

    /// <summary>The photo is red in its upper left corner and green in the lower right one.</summary>
    [Theory]
    [InlineData(90, false, 120, 160, "right top"), InlineData(180, false, 160, 120, "right bottom"), InlineData(270, false, 120, 160, "left bottom"), InlineData(0, true, 160, 120, "right top"), InlineData(90, true, 120, 160, "left top")]
    public void Pictures_and_videos_turn_the_same_way(int turn, bool mirror, int width, int height, string red)
    {
        var options = new Options { Edit = new Edit { Turn = turn, Mirror = mirror } };
        using var picture = new MagickImage(Make("photo.jpg", Formats.Png, options).Files[0]);
        Check(picture);

        string film = samples[$"corner-{turn}-{mirror}.mp4"];
        Ffmpeg.Run(["-loop", "1", "-i", samples["photo.jpg"], "-t", "1", "-r", "10", "-c:v", "libx264", "-pix_fmt", "yuv420p", film], null, default);
        string still = film + ".png";
        Ffmpeg.Run(["-i", samples.Convert(Path.GetFileName(film), Formats.Mp4, options).Files[0], "-frames:v", "1", still], null, default);
        using var frame = new MagickImage(still);
        Check(frame);

        void Check(MagickImage image)
        {
            Assert.Equal((width, height), ((int)image.Width, (int)image.Height));
            using var pixels = image.GetPixels();
            int x = red.StartsWith("left", StringComparison.Ordinal) ? 8 : width - 8, y = red.EndsWith("top", StringComparison.Ordinal) ? 8 : height - 8;
            var color = pixels.GetPixel(x, y).ToColor()!;
            Assert.True(color.R > 180 && color.G < 90, $"{color} at {x}, {y}");
        }
    }

    [Fact]
    public void Edges_are_cut_from_pictures_videos_and_animations()
    {
        var options = new Options { Edit = new Edit { Crop = Crop.Parse("1:1") } };
        using (var picture = new MagickImage(Make("turned.jpg", Formats.Jpg, options).Files[0]))
            Assert.Equal((120u, 120u), (picture.Width, picture.Height));
        var film = MediaInfo.Read(Make("film.mp4", Formats.Mp4, options).Files[0], Stop).Video!;
        Assert.Equal((180, 180), (film.Width, film.Height));
        foreach (var target in new[] { Formats.WebP, Formats.Mp4, Formats.Gif })
        {
            string file = Make("moving.gif", target, options).Files[0];
            if (target == Formats.Mp4)
                Assert.Equal(80, MediaInfo.Read(file, Stop).Video!.Width);
            else
                Assert.All(new MagickImageCollection(file), frame => Assert.True(frame.Page.Width == 80 || frame.Width <= 80));
        }

        using var moving = new MagickImage(Make("moving.png", Formats.WebP, options).Files[0]);
        Assert.Equal(80u, moving.Width);
    }

    [Theory]
    [InlineData("film.mp4", "mp4"), InlineData("film.mp4", "webm"), InlineData("film.mp4", "gif"), InlineData("film.mp4", "mp3"), InlineData("film.webm", "mp4"), InlineData("song.mp3", "mp3"), InlineData("song.wav", "flac"), InlineData("song.flac", "m4a"), InlineData("large.mkv", "mov")]
    public void Only_the_wanted_part_is_left(string name, string target)
    {
        var options = new Options { Edit = new Edit { Start = TimeSpan.FromSeconds(0.5), End = TimeSpan.FromSeconds(1.3) } };
        string file = Make(name, Formats.Find(target)!, options).Files[0];
        Assert.Equal(0.8, target == "gif" ? new MagickImageCollection(file).Sum(frame => frame.AnimationDelay) / 100.0 : Seconds(file), 0.12);
    }

    [Fact]
    public void A_part_begins_with_the_right_picture()
    {
        // Every second has a color of its own.
        string film = samples["colors.mp4"];
        Ffmpeg.Run(["-f", "lavfi", "-i", "color=red:s=64x64:d=1:r=30", "-f", "lavfi", "-i", "color=lime:s=64x64:d=1:r=30", "-f", "lavfi", "-i", "color=blue:s=64x64:d=1:r=30", "-filter_complex", "[0][1][2]concat=n=3", "-c:v", "libx264", "-g", "300", "-pix_fmt", "yuv420p", film], null, default);
        string part = Make("colors.mp4", Formats.Mp4, new Options { Edit = new Edit { Start = TimeSpan.FromSeconds(1.2), End = TimeSpan.FromSeconds(1.9) } }).Files[0], still = part + ".png";
        Ffmpeg.Run(["-i", part, "-frames:v", "1", still], null, default);
        using var frame = new MagickImage(still);
        var color = frame.GetPixels().GetPixel(32, 32).ToColor()!;
        Assert.True(color.G > 0xC000 && color.R < 0x3000 && color.B < 0x3000, color.ToString());
    }

    [Fact]
    public async Task What_a_part_of_a_video_will_take_is_not_guessed_too_high()
    {
        string film = samples["grainy.mp4"];
        Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=s=640x360:d=16:r=30", "-vf", "noise=alls=40:allf=t", "-c:v", "libx264", "-preset", "veryfast", "-b:v", "3M", "-maxrate", "3M", "-bufsize", "3M", "-pix_fmt", "yuv420p", film], null, default);
        var options = new Options { Edit = new Edit { Start = TimeSpan.FromSeconds(4) } };
        var guess = await Preview.SizeAsync(Source.Open(film), Formats.Mp4, options, TestContext.Current.CancellationToken);
        long real = new FileInfo(Make("grainy.mp4", Formats.Mp4, options).Files[0]).Length;
        Assert.InRange(guess!.Value.Bytes, real * 0.75, real * 1.3);
        Assert.InRange(guess.Value.Bytes, 1, new FileInfo(film).Length);
    }

    [Fact]
    public async Task What_is_said_before_is_what_comes_out()
    {
        string film = samples["promise.mp4"];
        Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=s=1280x720:d=6:r=30", "-f", "lavfi", "-i", "sine=duration=6", "-vf", "noise=alls=30:allf=t", "-c:v", "libx264", "-preset", "veryfast", "-b:v", "8M", "-g", "90", "-keyint_min", "90", "-sc_threshold", "0", "-pix_fmt", "yuv420p", "-c:a", "aac", film], null, default);
        async Task<Guess> Ask(Format target, Options options) => (await Preview.SizeAsync(Source.Open(film), target, options, Stop))!.Value;

        foreach (var options in new[] { new Options { MaxPixels = 480 }, new Options { MaxBytes = 700_000 }, new Options { MaxPixels = 2160, Fps = 60 }, new Options { Fps = 15 } })
        {
            var guess = await Ask(Formats.Mp4, options);
            var made = MediaInfo.Read(Make("promise.mp4", Formats.Mp4, options).Files[0], Stop).Video!;
            Assert.Equal(made.Shown, guess.Pixels ?? (1280, 720));
            Assert.Equal(made.Fps, guess.Fps ?? 30, 0.1);
        }

        // The same format, kept as it is: there is nothing to do, and nothing gets worse.
        // In another folder, that is a copy.
        var same = samples.Convert("promise.mp4", Formats.Mp4, new Options { Goal = VideoGoal.KeepAsIs });
        Assert.Equal("It is MP4 already.", same.Message!.ToString());
        Assert.Equal(File.ReadAllBytes(samples["promise.mp4"]), File.ReadAllBytes(same.Files[0]));
        // Without its edges it can't be, and that is said before and after.
        var cropped = new Options { Goal = VideoGoal.KeepAsIs, Edit = new Edit { Crop = Crop.Parse("1:1") } };
        Assert.Contains("encoded again", (await Ask(Formats.Mp4, cropped)).Note!.ToString(), StringComparison.Ordinal);
        Assert.Contains("encoded again", samples.Convert("promise.mp4", Formats.Mp4, cropped).Message!.ToString(), StringComparison.Ordinal);
        var cut = new Options { Goal = VideoGoal.KeepAsIs, Edit = new Edit { Start = TimeSpan.FromSeconds(4), End = TimeSpan.FromSeconds(5) } };
        var copy = await Ask(Formats.Mp4, cut);
        Assert.Contains("It begins at 0:03", copy.Note!.ToString(), StringComparison.Ordinal);
        Assert.Equal(new FileInfo(Make("promise.mp4", Formats.Mp4, cut).Files[0]).Length, (double)copy.Bytes, 2000d);
        // Everything of it is copied, and a part of it can't be: that is said before and after.
        Assert.Null((await Ask(Formats.Mov, new Options())).Note);
        var part = new Options { Edit = new Edit { Start = TimeSpan.FromSeconds(4), End = TimeSpan.FromSeconds(5) } };
        Assert.Contains("cut exactly", (await Ask(Formats.Mov, part)).Note!.ToString(), StringComparison.Ordinal);
        Assert.Contains("cut exactly", samples.Convert("promise.mp4", Formats.Mov, part).Message!.ToString(), StringComparison.Ordinal);
        // A copy is hardly any work, and AV1 is the most.
        double? Work(Format target, Options options) => Media.WorkFor(Source.Open(film), target, options, Stop);
        Assert.True(Work(Formats.Mov, new Options()) < Work(Formats.Mov, part) && Work(Formats.Mov, part) < Work(Formats.WebM, part));
        Assert.Contains("too long", (await Ask(Formats.Mp3, new Options { MaxBytes = 5_000 })).Problem!.ToString(), StringComparison.Ordinal);
    }

    [Theory, InlineData("mp4"), InlineData("mkv"), InlineData("m4a")]
    public void No_sound_from_before_the_start_stays_in_the_file(string target)
    {
        string film = samples["loud.mp4"];
        Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=s=320x240:d=10:r=25", "-f", "lavfi", "-i", "sine=duration=10", "-c:v", "libx264", "-g", "250", "-pix_fmt", "yuv420p", "-c:a", "aac", film], null, default);
        string made = Make("loud.mp4", Formats.Find(target)!, new Options { Edit = new Edit { Start = TimeSpan.FromSeconds(6.3), End = TimeSpan.FromSeconds(8.3) } }).Files[0];
        int parts = 0;
        Ffmpeg.Start(["-hide_banner", "-loglevel", "error", "-nostdin", .. target == "mkv" ? Array.Empty<string>() : ["-ignore_editlist", "1"], "-i", "file:" + made, "-map", "0:a:0", "-c", "copy", "-f", "framecrc", "-"], null, null, TimeSpan.FromMinutes(1), default, line => parts += line.StartsWith("0,", StringComparison.Ordinal) ? 1 : 0);
        Assert.InRange(parts, 80, 93); // 43 of them are a second
    }

    [Fact]
    public void Subtitles_come_out_of_a_video()
    {
        Assert.Contains("Hällo", File.ReadAllText(Make("words.mkv", Formats.Srt, new Options()).Files[0]), StringComparison.Ordinal);
        var none = samples.Convert("film.mp4", Formats.Srt, new Options());
        Assert.Equal(State.Failed, none.State);
        Assert.Contains("no subtitles", none.Message!.ToString(), StringComparison.Ordinal);
    }

    [Theory, InlineData(12), InlineData(90)]
    public async Task A_strip_shows_a_video_from_its_beginning_to_its_end(int seconds)
    {
        // Red until the middle, then blue. Up to a minute it is read at once, and from then on in single moments.
        string film = samples[$"strip{seconds}.mp4"];
        Ffmpeg.Run(["-f", "lavfi", "-i", $"color=red:s=160x90:d={seconds / 2}:r=10", "-f", "lavfi", "-i", $"color=blue:s=160x90:d={seconds / 2}:r=10", "-filter_complex", "[0][1]concat=n=2", "-c:v", "libx264", "-g", "20", "-pix_fmt", "yuv420p", film], null, default);
        var found = new System.Collections.Concurrent.ConcurrentDictionary<int, byte[]>();
        await Preview.MomentsAsync(Source.Open(film), TimeSpan.FromSeconds(seconds), 10, 44, (i, png) => found[i] = png, TestContext.Current.CancellationToken);
        Assert.Equal(Enumerable.Range(0, 10), found.Keys.Order());
        Assert.Equal("RRRRRBBBBB", string.Concat(found.OrderBy(one => one.Key).Select(one =>
        {
            using var picture = new MagickImage(one.Value);
            Assert.Equal(44u, picture.Height);
            var color = picture.GetPixels().GetPixel(20, 20).ToColor()!;
            return color.R > color.B ? 'R' : 'B';
        })));
    }

    [Fact]
    public async Task What_a_large_photo_will_take_is_guessed_from_a_part_of_it()
    {
        string photo = samples["grainy.png"];
        using (var picture = new MagickImage(MagickColors.SeaGreen, 2400, 1600))
        {
            picture.AddNoise(NoiseType.Gaussian);
            picture.Write(photo);
        }

        var guess = await Preview.SizeAsync(Source.Open(photo), Formats.Jpg, new Options(), TestContext.Current.CancellationToken);
        long real = new FileInfo(Make("grainy.png", Formats.Jpg, new Options()).Files[0]).Length;
        Assert.InRange(guess!.Value.Bytes, real * 0.75, real * 1.3);
    }

    [Fact]
    public void A_part_behind_the_end_is_said()
    {
        var job = samples.Convert("film.mp4", Formats.Mp4, new Options { Edit = new Edit { Start = TimeSpan.FromMinutes(5) } });
        Assert.Equal(State.Failed, job.State);
        Assert.Contains("only 0:02", job.Message!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Alike_videos_are_joined_without_loss()
    {
        var jobs = await Together(["film.mp4", "film.mp4", "film.mp4"], Formats.Mp4);
        Assert.All(jobs, job => Assert.True(job.State == State.Done, job.Message?.ToString() + job.Problem));
        string file = Assert.Single(jobs.SelectMany(job => job.Files).Distinct());
        Assert.Equal(6, Seconds(file), 0.2);
        Assert.Single(Directory.GetFileSystemEntries(jobs[0].Options.Folder!));
    }

    [Fact]
    public async Task Different_videos_are_joined_and_parts_of_them_too()
    {
        Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc=s=100x200:d=1:r=25", samples["silent.mp4"]], null, default);
        var jobs = await Together(["film.webm", "silent.mp4", "film.avi"], Formats.Mp4, (i, options) => i == 2 ? options with { Edit = new Edit { End = TimeSpan.FromSeconds(1) } } : options);
        Assert.All(jobs, job => Assert.True(job.State == State.Done, job.Message?.ToString() + job.Problem));
        var info = MediaInfo.Read(jobs[0].Files[0], Stop);
        Assert.Equal((320, 180), (info.Video!.Width, info.Video.Height));
        Assert.NotNull(info.Sound);
        Assert.Equal(4, Seconds(jobs[0].Files[0]), 0.2);
    }

    [Fact]
    public async Task What_is_joined_becomes_as_large_as_the_largest_and_that_is_known_before()
    {
        Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=s=1280x720:d=13:r=30", "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", samples["wide.mp4"]], null, default);
        var jobs = await Together(["film.mp4", "wide.mp4"], Formats.Mp4);
        Assert.All(jobs, job => Assert.True(job.State == State.Done, job.Message?.ToString() + job.Problem));
        var info = MediaInfo.Read(jobs[0].Files[0], Stop);
        Assert.Equal((1280, 720, 30), (info.Video!.Width, info.Video.Height, (int)Math.Round(info.Video.Fps)));
        long size = new FileInfo(jobs[0].Files[0]).Length;

        var (whole, problems) = await Preview.JoinedAsync(jobs, Stop);
        Assert.Empty(problems);
        Assert.Equal((1280, 720), whole!.Value.Pixels);
        Assert.InRange(whole.Value.Bytes, size * 0.6, size * 1.6);

        // The limit is for all of them together, and smaller ones don't fill it up.
        long limit = size / 3;
        var small = await Together(["film.mp4", "wide.mp4"], Formats.Mp4, (_, options) => options with { MaxBytes = limit });
        Assert.InRange(new FileInfo(small[0].Files[0]).Length, limit / 3, limit);
        Assert.Equal(limit, (await Preview.JoinedAsync(small, Stop)).Whole!.Value.Bytes);
        var roomy = await Together(["film.mp4", "wide.mp4"], Formats.Mp4, (_, options) => options with { MaxBytes = 500_000_000 });
        Assert.InRange(new FileInfo(roomy[0].Files[0]).Length, size * 0.8, size * 1.2);
        var tiny = new Job(jobs[0].Source, Formats.Mp4, jobs[0].Options with { MaxBytes = 1000 });
        Assert.NotNull((await Preview.JoinedAsync([tiny, jobs[1]], Stop)).Whole!.Value.Problem);
    }

    [Fact]
    public void An_mp4_stays_one_unless_something_else_is_chosen()
    {
        var film = Source.Open(samples["film.mp4"]);
        Assert.Equal(Formats.Mp4, Formats.TargetsOf(film)[0]);
        // To keep it as it is in the format that it has is nothing to do, and that is said before.
        Assert.NotNull(Conversion.WhyLeft(new Job(film, Formats.Mp4, new Options { Goal = VideoGoal.KeepAsIs })));
        Assert.Null(Conversion.WhyLeft(new Job(film, Formats.Mkv, new Options { Goal = VideoGoal.KeepAsIs })));
        Assert.Null(Conversion.WhyLeft(new Job(film, Formats.Mp4, new Options { Goal = VideoGoal.KeepAsIs, Edit = new Edit { End = TimeSpan.FromSeconds(1) } })));
    }

    [Fact]
    public void Where_nothing_is_left_nobody_says_that_the_file_is_damaged()
    {
        var length = Ffmpeg.Measure(samples["film.mp4"], default);
        var job = samples.Convert("film.mp4", Formats.Mp4, new Options { Edit = new Edit { Start = length - TimeSpan.FromMilliseconds(10) } });
        Assert.Contains("nothing is left", job.Message!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sounds_are_joined()
    {
        var jobs = await Together(["song.mp3", "song.wav", "song.opus"], Formats.Mp3);
        Assert.All(jobs, job => Assert.True(job.State == State.Done, job.Message?.ToString() + job.Problem));
        Assert.Equal(6, Seconds(jobs[0].Files[0]), 0.25);
    }

    [Fact]
    public async Task A_damaged_one_does_not_keep_the_others_from_being_joined()
    {
        File.WriteAllText(samples["broken.mp4"], "nothing");
        var jobs = await Together(["film.mp4", "broken.mp4", "film.mp4"], Formats.Mp4);
        Assert.Equal([State.Done, State.Failed, State.Done], jobs.Select(job => job.State));
        Assert.Equal(4, Seconds(jobs[0].Files[0]), 0.2);
    }

    [Fact]
    public async Task Two_lists_are_two_files()
    {
        var jobs = await Together(["song.mp3", "song.wav", "song.mp3", "song.flac"], Formats.Mp3, (i, options) => options with { Group = i < 2 ? "a" : "b" });
        Assert.Equal(2, jobs.SelectMany(job => job.Files).Distinct().Count());
    }

    [Fact]
    public void Quiet_sound_becomes_as_loud_as_usual()
    {
        Ffmpeg.Run(["-i", samples["song.wav"], "-af", "volume=-30dB", samples["quiet.wav"]], null, default);
        double Loud(string path)
        {
            var (_, errors) = Ffmpeg.Start(["-hide_banner", "-nostdin", "-i", path, "-af", "volumedetect", "-f", "null", "-"], null, null, null, Stop);
            return double.Parse(System.Text.RegularExpressions.Regex.Match(errors, @"mean_volume: (-?[\d.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        Assert.True(Loud(Make("quiet.wav", Formats.Wav, new Options { EvenVolume = true }).Files[0]) > Loud(samples["quiet.wav"]) + 10);
    }

    [Fact]
    public void Sound_gets_louder_by_as_much_as_somebody_wants()
    {
        Ffmpeg.Run(["-i", samples["song.wav"], "-af", "volume=-30dB", samples["quieter.wav"]], null, default);
        double Loud(string path, string what)
        {
            var (_, errors) = Ffmpeg.Start(["-hide_banner", "-nostdin", "-i", path, "-af", "volumedetect", "-f", "null", "-"], null, null, null, Stop);
            return double.Parse(System.Text.RegularExpressions.Regex.Match(errors, what + @"_volume: (-?[\d.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        double before = Loud(samples["quieter.wav"], "mean");
        Assert.Equal(before + 12, Loud(Make("quieter.wav", Formats.Wav, new Options { Louder = 12 }).Files[0], "mean"), 0.7);
        // It never gets so loud that it is cut off.
        Assert.InRange(Loud(Make("quieter.wav", Formats.Wav, new Options { Louder = 30 }).Files[0], "max"), -20, -0.3);
        Assert.InRange(Loud(Make("song.wav", Formats.Mp3, new Options { Louder = 30 }).Files[0], "max"), -3, 0);
    }

    [Theory]
    [InlineData(null, null), InlineData(270, 10)]
    public async Task How_large_a_gif_becomes_is_known_before(int? height, int? fps)
    {
        string film = samples["long.mp4"];
        if (!File.Exists(film))
            Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=s=1280x720:d=14:r=30", "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", film], null, default);
        var options = new Options { MaxPixels = height, Fps = fps };
        var guess = await Preview.SizeAsync(Source.Open(film), Formats.Gif, options, Stop);
        long real = new FileInfo(Make("long.mp4", Formats.Gif, options).Files[0]).Length;
        Assert.InRange(guess!.Value.Bytes, real * 0.6, real * 1.6);
    }

    [Fact]
    public async Task A_video_plays_from_a_moment_to_its_end_and_stops_when_asked()
    {
        var source = Source.Open(samples["film.mp4"]);
        var (from, to) = (TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1.5));
        var times = new List<TimeSpan>();
        Player.Frame? last = null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using (var player = new Player(source, from, to, new Edit { Turn = 90 }, 120, (at, frame) => { times.Add(at); last = frame ?? last; }))
            await player.Work.WaitAsync(TimeSpan.FromSeconds(60), Stop);
        Assert.True(watch.Elapsed >= to - from, "It takes as long as it is.");
        Assert.Equal(times.Order(), times);
        Assert.Equal(from.TotalSeconds, times[0].TotalSeconds, 0.3);
        Assert.Equal(to, times[^1]);
        Assert.True(last!.Height <= 120 && last.Height > last.Width, "It is turned.");
        Assert.Equal(last.Width * last.Height * 4, last.Pixels.Length);

        var begun = new TaskCompletionSource();
        var stopped = new Player(Source.Open(samples["song.mp3"]), TimeSpan.Zero, TimeSpan.FromMinutes(5), Edit.None, 120, (_, _) => begun.TrySetResult());
        await begun.Task.WaitAsync(TimeSpan.FromSeconds(60), Stop);
        stopped.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped.Work.WaitAsync(TimeSpan.FromSeconds(10), Stop));
    }

    /// <summary>It fails or ends. A button that says "Pause" forever would be worse.</summary>
    [Fact]
    public async Task Playing_what_is_no_longer_there_ends()
    {
        string gone = samples["gone.mp4"];
        File.Copy(samples["film.mp4"], gone, true);
        var source = Source.Open(gone);
        File.WriteAllBytes(gone, File.ReadAllBytes(gone)[..200]);
        using var player = new Player(source, TimeSpan.Zero, TimeSpan.FromSeconds(1), Edit.None, 120, (_, _) => { });
        var ended = await Task.WhenAny(player.Work, Task.Delay(TimeSpan.FromSeconds(30), Stop));
        Assert.Same(player.Work, ended);
        _ = player.Work.Exception;
    }

    [Fact]
    public async Task Everyone_gets_the_name_that_was_promised()
    {
        string folder = samples.Empty();
        List<Source> mixed = [];
        for (int i = 1; i <= 4; i++)
        {
            string path = Path.Combine(folder, $"IMG {i}" + (i % 2 == 0 ? ".png" : ".jpg"));
            // The first are the largest, so that they are done last.
            using (var picture = new MagickImage(MagickColors.SteelBlue, (uint)(2600 - i * 600), 1200))
                picture.Write(path);
            mixed.Add(Source.Open(path));
        }

        async Task<List<Job>> Named(string pattern, Format target)
        {
            var jobs = mixed.Select((source, i) => new Job(source, target, new Options { LeaveSame = true, NamePattern = pattern, Number = i + 1, Count = 4 })).ToList();
            await Conversion.RunAsync(jobs, stop: Stop);
            Assert.All(jobs, job => Assert.True(job.State == State.Done, $"{job.Message}"));
            return jobs;
        }

        // Two of them are JPG already. They are copied, and lose nothing.
        var walks = await Named("Walk {number}", Formats.Jpg);
        Assert.Equal(["Walk 1.jpg", "Walk 2.jpg", "Walk 3.jpg", "Walk 4.jpg"], walks.Select(job => Path.GetFileName(job.Files[0])));
        Assert.Equal(File.ReadAllBytes(mixed[0].Path), File.ReadAllBytes(walks[0].Files[0]));
        Assert.Equal("It is JPG already.", walks[0].Message!.ToString());

        // One name for all of them: the numbers follow the list, and what is there keeps its name.
        File.WriteAllText(Path.Combine(folder, "Trip (2).webp"), "mine");
        Assert.Equal(["Trip.webp", "Trip (3).webp", "Trip (4).webp", "Trip (5).webp"], (await Named("Trip", Formats.WebP)).Select(job => Path.GetFileName(job.Files[0])));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "Trip (2).webp")));

        // Beside the original and with its name, there is nothing to do.
        var alone = new Job(mixed[0], Formats.Jpg, new Options { LeaveSame = true });
        await Conversion.RunAsync([alone], stop: Stop);
        Assert.Equal(State.Skipped, alone.State);
        Assert.Contains("{name", Names.Check("{name")!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Videos_keep_when_and_where_they_were_recorded()
    {
        const string Place = "+52.5200+013.4050+034.000/";
        string phone = samples["phone.mov"];
        Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=size=320x240:rate=30:duration=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-metadata", "creation_time=2024-05-06T07:08:09Z", "-metadata", "com.apple.quicktime.location.ISO6709=" + Place,
            "-metadata", "com.apple.quicktime.model=iPhone 15", "-metadata", "com.apple.quicktime.creationdate=2024-05-06T19:08:09+1200", "-movflags", "use_metadata_tags", phone], null, default);
        Assert.Equal(new DateTime(2024, 5, 6, 19, 8, 9), MediaInfo.Read(phone, default).TakenOn);
        foreach (var options in new[] { new Options(), new Options { Goal = VideoGoal.KeepAsIs }, new Options { MaxPixels = 120 }, new Options { Edit = new Edit { End = TimeSpan.FromSeconds(1) } } })
            foreach (var target in new[] { Formats.Mp4, Formats.Mkv })
            {
                var made = MediaInfo.Read(Make("phone.mov", target, options).Files[0], default);
                Assert.StartsWith("2024-05-06T07:08:09", made.Taken, StringComparison.Ordinal);
                Assert.Equal("iPhone 15", made.Details["com.apple.quicktime.model"]);
                Assert.Equal(Place, made.Details["com.apple.quicktime.location.ISO6709"]);
                Assert.StartsWith("+52.5200+013.4050", made.Details["location"], StringComparison.Ordinal);
            }

        foreach (var target in new[] { Formats.Mp4, Formats.Mov, Formats.Mkv })
        {
            Assert.DoesNotContain("52.5200", Ffmpeg.Describe(Make("phone.mov", target, new Options { RemoveLocation = true }).Files[0], default), StringComparison.Ordinal);
            string nothing = Ffmpeg.Describe(Make("phone.mov", target, new Options { RemoveDetails = true }).Files[0], default);
            foreach (string part in new[] { "52.5200", "2024-05", "iPhone" })
                Assert.DoesNotContain(part, nothing, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("1920", 1920, null), InlineData("1,920", 1920, null), InlineData("30.000", 30000, null), InlineData("1 200", 1200, null), InlineData("50%", null, 0.5), InlineData("%50", null, 0.5), InlineData("50 %", null, 0.5)]
    [InlineData("1,92", null, null), InlineData("0", null, null), InlineData("40,000", null, null), InlineData("120%", null, null), InlineData("big", null, null)]
    public void A_size_is_read_as_people_write_it(string text, int? pixels, double? share)
    {
        Assert.Equal(pixels is not null || share is not null, Services.Choices.TryReadSide(text, out int? readPixels, out double? readShare));
        if (pixels is not null || share is not null)
            Assert.Equal((pixels, share), (readPixels, readShare));
    }

    [Theory]
    [InlineData("Contract", "Tickets", 2, "Contract + Tickets"), InlineData("Page 1", "Page 9", 9, "Page 1 - Page 9"), InlineData("scan", "scan", 3, "scan + 2"), InlineData("Logo", "DSC_101", 4, "Logo + 3")]
    public void Files_that_become_one_say_what_is_in_it(string first, string last, int count, string name) => Assert.Equal(name, Names.Together(first, last, count));

    [Fact]
    public void A_picture_of_a_video_can_have_any_format_and_is_as_high_as_someone_says()
    {
        var video = MediaInfo.Read(samples["large.mkv"], Stop).Video!.Shown;
        foreach (var target in new[] { Formats.Png, Formats.Jpg, Formats.WebP, Formats.Tiff })
            Assert.Equal(video, Preview.PixelsOf(Make("large.mkv", target, new Options { Quality = Quality.Best }).Files[0], target));
        Make("large.mkv", Formats.Png, new Options { MaxBytes = 100_000_000 });
        var small = Preview.PixelsOf(Make("large.mkv", Formats.Png, new Options { MaxPixels = 120 }).Files[0], Formats.Png)!.Value;
        Assert.Equal(120, Math.Min(small.Width, small.Height));
        Assert.Equal((double)video.Width / video.Height, (double)small.Width / small.Height, 0.02);
    }

    [Fact]
    public async Task What_was_converted_before_is_left_out_also_in_the_same_format()
    {
        string folder = samples.Empty(), photo = Path.Combine(folder, "photo.jpg");
        File.Copy(samples["photo.jpg"], photo);
        Job Again() => new(Source.Open(photo), Formats.Jpg, new Options { SkipExisting = true, MaxPixels = 200 });
        var first = Again();
        Assert.Null(Conversion.WhyLeft(first));
        await Conversion.RunAsync([first], stop: Stop);
        Assert.Equal(State.Done, first.State);
        var second = Again();
        Assert.Equal(NothingToDoException.IsThere, Conversion.WhyLeft(second));
        await Conversion.RunAsync([second], stop: Stop);
        Assert.Equal((State.Skipped, 2), (second.State, Directory.GetFiles(folder).Length));
    }

    [Fact]
    public async Task A_pause_holds_everything_and_then_it_goes_on()
    {
        using var pause = new Pause();
        pause.Set(true);
        var jobs = new[] { "photo.jpg", "clear.png" }.Select(name => new Job(Source.Open(samples[name]), Formats.WebP, new Options { Folder = samples.Empty() })).ToList();
        jobs.Add(new Job(Source.Open(samples["film.webm"]), Formats.Mp4, new Options { Folder = samples.Empty() }));
        var work = Conversion.RunAsync(jobs, stop: Stop, pause: pause);
        await Task.Delay(700, Stop);
        Assert.All(jobs, job => Assert.NotEqual(State.Done, job.State));
        pause.Set(false);
        await work;
        Assert.All(jobs, job => Assert.Equal(State.Done, job.State));
    }

    [Fact]
    public async Task A_pause_in_the_middle_holds_ffmpeg()
    {
        using var pause = new Pause();
        var job = new Job(Source.Open(samples["long.mp4"] is var path && File.Exists(path) ? path : Long(path)), Formats.WebM, new Options { Folder = samples.Empty(), Quality = Quality.Best });
        var work = Conversion.RunAsync([job], stop: Stop, pause: pause);
        for (int i = 0; i < 600 && job.Progress < 0.02 && !work.IsCompleted; i++)
            await Task.Delay(20, Stop);
        Assert.False(work.IsCompleted);
        pause.Set(true);
        await Task.Delay(400, Stop);
        double held = job.Progress;
        await Task.Delay(1200, Stop);
        Assert.Equal(held, job.Progress);
        Assert.False(work.IsCompleted);
        pause.Set(false);
        await work;
        Assert.Equal(State.Done, job.State);

        static string Long(string path)
        {
            Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=12", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", path], null, default);
            return path;
        }
    }

    [Fact]
    public async Task One_can_be_stopped_alone()
    {
        using var pause = new Pause();
        pause.Set(true);
        var jobs = new[] { "photo.jpg", "clear.png" }.Select(name => new Job(Source.Open(samples[name]), Formats.WebP, new Options { Folder = samples.Empty() })).ToList();
        var work = Conversion.RunAsync(jobs, stop: Stop, pause: pause);
        jobs[0].Stop();
        pause.Set(false);
        await work;
        Assert.Equal([State.Stopped, State.Done], jobs.Select(job => job.State));
    }

    [Fact]
    public void Time_left_is_about_right_and_does_not_jump()
    {
        var left = new TimeLeft();
        TimeSpan? said = null, before = null;
        for (double at = 0; at < 60; at += 0.1)
        {
            said = left.Add(at, at / 100);
            Assert.True(said is null || before is null || Math.Abs((said.Value - before.Value).TotalSeconds) < 3, $"{before} {said}");
            before = said;
        }

        Assert.Equal(40, said!.Value.TotalSeconds, 3.0);
        Assert.Equal(["5 s left", "45 s left", "2 min left", "1 h 5 min left"], new[] { 1, 41, 61, 3900 }.Select(seconds => TimeLeft.Say(TimeSpan.FromSeconds(seconds)).ToString()));
    }

    [Fact]
    public async Task Names_follow_a_pattern()
    {
        Assert.Null(Names.Check("{name}-{date} {number}"));
        Assert.Contains("{year}", Names.Check("{year}")!.ToString(), StringComparison.Ordinal);
        Assert.NotNull(Names.Check("a/b"));
        Assert.NotNull(Names.Check(".."));
        Assert.Equal(["Party", "Party.v2"], new[] { "Party.jpg", "Party.v2" }.Select(pattern => new Options { NamePattern = pattern }.NameFor(Source.Open(samples["photo.jpg"]))));
        string folder = samples.Empty();
        var jobs = new[] { "clear.png", "photo.jpg" }.Select((name, i) => new Job(Source.Open(samples[name]), Formats.WebP, new Options { Folder = folder, NamePattern = "{number} {name}-small", Number = i + 1 })).ToList();
        await Conversion.RunAsync(jobs, stop: Stop);
        Assert.Equal(["1 clear-small.webp", "2 photo-small.webp"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("007", new Options { NamePattern = "{number}", Number = 7, Count = 120 }.NameFor(jobs[0].Source));
        Assert.Equal("Beach 1.jpg", Names.Example("{name} {number}"));
    }
}
