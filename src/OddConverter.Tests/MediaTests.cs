using OddConverter.Engine;

namespace OddConverter.Tests;

public sealed class MediaTests(Samples samples)
{
    private (string Path, MediaInfo Info, Job Job) Make(string name, Format target, Options? options = null)
    {
        var job = samples.Convert(name, target, options);
        Assert.True(job.State == State.Done, job.Message?.ToString());
        return (job.Files[0], MediaInfo.Read(job.Files[0], default), job);
    }

    [Fact]
    public void What_plays_everywhere_is_copied()
    {
        var (_, info, _) = Make("film.mts", Formats.Mp4);
        Assert.Equal(("h264", "aac"), (info.Video!.Codec, info.Sound!.Codec));
        var original = MediaInfo.Read(samples["film.mts"], default);
        Assert.Equal(original.Length.TotalSeconds, info.Length.TotalSeconds, 0.15);
        // Encoding again would leave the name of the encoder's settings changed; copying leaves every picture as it was.
        Assert.Equal(Pictures(samples["film.mts"]), Pictures(samples.Convert("film.mts", Formats.Mp4).Files[0]));
    }

    private static string Pictures(string path)
    {
        string list = Path.GetTempFileName();
        Ffmpeg.Run(["-i", path, "-map", "0:v", "-f", "md5", list], null, default);
        string result = File.ReadAllText(list);
        File.Delete(list);
        return result;
    }

    [Fact]
    public void Everything_else_becomes_what_plays_everywhere()
    {
        foreach (var name in new[] { "film.webm", "film.avi", "hdr.mov", "large.mkv" })
        {
            var info = Make(name, Formats.Mp4).Info;
            Assert.True(info.Video!.IsOrdinary && info.Video.Codec == "h264", name);
            Assert.True(info.Sound!.Codec is "aac" or "mp3", name);
        }
    }

    [Fact]
    public void Hdr_is_bright_enough_as_ordinary_video_and_stays_hdr_as_h265()
    {
        var (_, info, job) = Make("hdr.mov", Formats.Mp4);
        Assert.False(info.Video!.IsHdr);
        Assert.Contains("bt709", info.Video.Colors, StringComparison.Ordinal);
        Assert.Contains("HDR", job.Message!.ToString(), StringComparison.Ordinal);

        info = Make("hdr.mov", Formats.Mkv, new Options { Codec = VideoCodec.H265, Quality = Quality.Small }).Info;
        Assert.True(info.Video!.IsHdr);
        info = Make("hdr.mov", Formats.Mp4, new Options { Goal = VideoGoal.KeepAsIs }).Info;
        Assert.True(info.Video!.IsHdr);
    }

    [Fact]
    public void A_copy_has_nothing_from_before_its_start_that_nobody_was_told_about()
    {
        using var folder = new TemporaryFolder();
        foreach (string name in new[] { "secret.mp4", "secret.mkv", "secret.ts" })
        {
            // A whole picture every four seconds
            string film = Path.Combine(folder.Path, name);
            Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=size=320x240:rate=25:duration=20", "-f", "lavfi", "-i", "sine=duration=20", "-c:v", "libx264", "-g", "100", "-keyint_min", "100", "-sc_threshold", "0", "-c:a", "aac", film], null, default);
            var source = Source.Open(film);
            var edit = new Edit { Start = TimeSpan.FromSeconds(9.5), End = TimeSpan.FromSeconds(14) };
            var options = new Options { Goal = VideoGoal.KeepAsIs, Edit = edit, Folder = Path.Combine(folder.Path, "out " + name) };
            Directory.CreateDirectory(options.Folder);
            var (files, note) = Conversion.Convert(source, Formats.Mp4, options, _ => { }, default);
            // It says where it begins, plays from there, and has no more pictures in it than that.
            Assert.Contains("It begins at 0:08", note!.ToString(), StringComparison.Ordinal);
            var info = MediaInfo.Read(files[0], default);
            Assert.InRange(info.Length.TotalSeconds, 5.8, 6.5); // of a TS, the sound begins a moment earlier than the picture
            int pictures = 0;
            Ffmpeg.Start(["-hide_banner", "-loglevel", "error", "-nostdin", "-ignore_editlist", "1", "-i", "file:" + files[0], "-map", "0:v:0", "-c", "copy", "-f", "framecrc", "-"], null, null, TimeSpan.FromMinutes(1), default, line => pictures += line.StartsWith("0,", StringComparison.Ordinal) ? 1 : 0);
            Assert.InRange(pictures, 145, 156);
        }
    }

    [Fact]
    public void Upright_videos_stay_upright()
    {
        // Copied: the note about it stays. Encoded: the picture itself is turned.
        Assert.Equal((180, 320), Make("turned.mov", Formats.Mp4).Info.Video!.Shown);
        var encoded = Make("turned.mov", Formats.Mp4, new Options { Codec = VideoCodec.H265 }).Info.Video!;
        Assert.Equal((180, 320, 0), (encoded.Width, encoded.Height, encoded.Rotation));
        Assert.Equal((90, 160), Make("turned.mov", Formats.Mp4, new Options { MaxPixels = 90 }).Info.Video!.Shown);
    }

    [Fact]
    public void Videos_fit()
    {
        long size = new FileInfo(samples["large.mkv"]).Length;
        foreach (var (target, most) in new[] { (Formats.Mp4, size / 10), (Formats.WebM, size / 10), (Formats.Mp4, 60_000L), (Formats.Gif, 200_000L) })
        {
            var (path, info, _) = Make("large.mkv", target, new Options { MaxBytes = most });
            Assert.InRange(new FileInfo(path).Length, most / 5, most);
            Assert.InRange(info.Length.TotalSeconds, 1.8, 2.3);
        }

        var job = samples.Convert("large.mkv", Formats.Mp4, new Options { MaxBytes = 5000 });
        Assert.Equal(State.Failed, job.State);
        Assert.Contains("too long", job.Message!.ToString(), StringComparison.Ordinal);
        Assert.Equal(NothingToDoException.FitsAlready, samples.Convert("film.mp4", Formats.Mp4, new Options { MaxBytes = 100_000_000 }).Message);
    }

    [Fact]
    public void Videos_that_are_small_already_fit_as_another_kind_too()
    {
        Ffmpeg.Run(["-f", "lavfi", "-i", "testsrc2=s=320x180:r=30:d=2", "-vf", "noise=alls=12:allf=t", "-c:v", "libx265", "-preset", "medium", "-crf", "34", "-x265-params", "log-level=error", "-pix_fmt", "yuv420p", samples["dense.mov"]], null, default);
        long most = new FileInfo(samples["dense.mov"]).Length + 2000;
        Assert.True(new FileInfo(Make("dense.mov", Formats.Mp4).Path).Length > most, "this shows nothing");
        Assert.InRange(new FileInfo(Make("dense.mov", Formats.Mp4, new Options { MaxBytes = most }).Path).Length, most / 3, most);
    }

    [Fact]
    public void Lost_sound_tracks_are_named()
    {
        Ffmpeg.Run(["-i", samples["large.mkv"], "-map", "0:v", "-map", "0:a", "-map", "0:a", "-c", "copy", samples["two.mkv"]], null, default);
        var (_, info, job) = Make("two.mkv", Formats.Mp4, new Options { MaxBytes = 300_000 });
        Assert.Single(info.Sounds);
        Assert.Equal((true, "There was only room for one of the 2 sound tracks."), (job.Message!.IsLoss, job.Message.ToString()));
        Assert.Equal(2, Make("two.mkv", Formats.Mp4).Info.Sounds.Count);
    }

    [Fact]
    public void Videos_without_a_length_fit()
    {
        // Browsers record like this: written in one go, so the length is not in the file.
        Ffmpeg.Run(["-i", samples["film.webm"], "-c", "copy", "-live", "1", "-f", "webm", samples["recorded.webm"]], null, default);
        Assert.Equal(TimeSpan.Zero, MediaInfo.Read(samples["recorded.webm"], default).Length);
        long most = new FileInfo(samples["recorded.webm"]).Length / 2;
        var (path, info, _) = Make("recorded.webm", Formats.Mp4, new Options { MaxBytes = most });
        Assert.InRange(new FileInfo(path).Length, 1000, most);
        Assert.InRange(info.Length.TotalSeconds, 1.8, 2.3);
        Assert.InRange(new FileInfo(Make("recorded.webm", Formats.Mp3, new Options { MaxBytes = 12_000 }).Path).Length, 3000, 12_000);
    }

    [Fact]
    public void Sound_of_every_rate_becomes_Ogg_and_Opus()
    {
        foreach (var (rate, channels) in new[] { (8000, "mono"), (11025, "mono"), (16000, "mono"), (22050, "mono"), (48000, "mono"), (88200, "stereo"), (96000, "stereo"), (48000, "5.1(side)") })
        {
            string name = $"{rate}{channels}.{(channels.StartsWith('5') ? "ac3" : "wav")}";
            Ffmpeg.Run(["-f", "lavfi", "-i", $"sine=440:d=1:r={rate}", "-af", $"aformat=channel_layouts={channels}", samples[name]], null, default);
            foreach (var target in new[] { Formats.Ogg, Formats.Opus })
                Assert.InRange(Make(name, target, new Options { Quality = Quality.Best }).Info.Length.TotalSeconds, 0.9, 1.2);
        }

        Assert.StartsWith("5.1", Make("480005.1(side).ac3", Formats.Opus).Info.Sound!.Channels, StringComparison.Ordinal);
        Assert.InRange(new FileInfo(Make("song.wav", Formats.Ogg, new Options { MaxBytes = 12_000 }).Path).Length, 3000, 12_000);
    }

    [Fact]
    public void Pixels_that_are_not_square_stay_in_shape()
    {
        Ffmpeg.Run(["-i", samples["film.mp4"], "-vf", "scale=360:288,setsar=64/45", "-c:v", "libx264", samples["dvd.mp4"]], null, default);
        var video = Make("dvd.mp4", Formats.Gif).Info.Video!;
        Assert.Equal(16 / 9.0, (double)video.Width / video.Height, 0.03);
    }

    [Fact]
    public void Location_can_be_removed()
    {
        Assert.Contains("+52.5200", Ffmpeg.Describe(Make("film.mp4", Formats.Mov).Path, default), StringComparison.Ordinal);
        foreach (var target in new[] { Formats.Mp4, Formats.Mov })
        {
            string text = Ffmpeg.Describe(Make("film.mp4", target, new Options { RemoveLocation = true }).Path, default);
            Assert.DoesNotContain("+52.5200", text, StringComparison.Ordinal);
            Assert.Contains("Holiday", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Holiday", Ffmpeg.Describe(Make("film.mp4", target, new Options { RemoveDetails = true }).Path, default), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Subtitles_and_titles_stay()
    {
        Assert.Equal("mov_text", Assert.Single(Make("words.mkv", Formats.Mp4).Info.Texts).Codec);
        Assert.Equal("webvtt", Assert.Single(Make("words.mkv", Formats.WebM).Info.Texts).Codec);
        foreach (var target in new[] { Formats.Mp3, Formats.M4a, Formats.Flac, Formats.Ogg, Formats.Opus, Formats.Aiff })
            Assert.Contains("Tön", Ffmpeg.Describe(Make("song.wav", target).Path, default), StringComparison.Ordinal);
        foreach (var target in new[] { Formats.M4a, Formats.Flac })
            Assert.NotNull(Make("song.mp3", target).Info.Cover);
    }

    [Fact]
    public void Sound_is_copied_out_of_a_video()
    {
        var (_, info, _) = Make("film.mp4", Formats.M4a);
        Assert.Equal(MediaInfo.Read(samples["film.mp4"], default).Sound!.Kbps, info.Sound!.Kbps, 8.0);
        Assert.Null(info.Video);
    }

    [Fact]
    public void Sound_can_be_left_out_and_made_small()
    {
        Assert.Null(Make("film.mp4", Formats.Mp4, new Options { RemoveSound = true }).Info.Sound);
        Assert.InRange(new FileInfo(Make("song.wav", Formats.Mp3, new Options { MaxBytes = 12_000 }).Path).Length, 5000, 12_000);
        Assert.Equal(State.Failed, samples.Convert("song.wav", Formats.Flac, new Options { MaxBytes = 2000 }).State);
    }

    [Fact]
    public void A_damaged_video_says_so()
    {
        var bytes = File.ReadAllBytes(samples["film.mp4"]);
        File.WriteAllBytes(samples["cut.mp4"], bytes[..(bytes.Length / 3)]);
        var job = samples.Convert("cut.mp4", Formats.WebM);
        Assert.Contains("damaged", job.Message?.Text ?? "nothing said", StringComparison.Ordinal);

        Ffmpeg.Run(["-i", samples["large.mkv"], "-c:v", "libx264", "-b:v", "1500k", "-pix_fmt", "yuv420p", samples["hole.mp4"]], null, default);
        bytes = File.ReadAllBytes(samples["hole.mp4"]);
        Array.Clear(bytes, bytes.Length / 2, 20_000);
        File.WriteAllBytes(samples["hole.mp4"], bytes);
        foreach (var target in new[] { Formats.WebM, Formats.Gif, Formats.Mp3 })
            Assert.Equal(Problems.PartsDamaged, Make("hole.mp4", target).Job.Message);
        File.WriteAllBytes(samples["noise.mp4"], [.. bytes[..40], .. Enumerable.Range(0, 5000).Select(i => (byte)(i * 7))]);
        job = samples.Convert("noise.mp4", Formats.Mp3);
        Assert.Equal((State.Failed, Problems.Damaged), (job.State, job.Message!));
    }

    [Fact]
    public void Long_videos_get_smaller_pictures_instead_of_blurred_ones()
    {
        var large = Media.Fit.Choose(8_000_000, 1920, 1080, 30, true)!;
        Assert.Equal((1920, 1080, 30.0), (large.Width, large.Height, large.Fps));
        var small = Media.Fit.Choose(400_000, 1920, 1080, 60, true)!;
        Assert.InRange(small.Height, 240, 500);
        Assert.True(small.Fps <= 30);
        Assert.Null(Media.Fit.Choose(20_000, 1920, 1080, 30, true));
    }

    [Fact]
    public void Reads_what_FFmpeg_says()
    {
        var info = MediaInfo.Parse("""
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'x.mov':
              Duration: 01:02:03.50, start: 0.000000, bitrate: 1936 kb/s
              Stream #0:0[0x1](und): Video: hevc (Main 10) (hvc1 / 0x31637668), yuv420p10le(tv, bt2020nc/bt2020/arib-std-b67), 3840x2160 [SAR 1:1 DAR 16:9], 1852 kb/s, 29.97 fps, 30 tbr, 600 tbn (default)
                Side data:
                  DOVI configuration record: version: 1.0, profile: 8, level: 5, rpu flag: 1
                  displaymatrix: rotation of -90.00 degrees
              Stream #0:1[0x2](eng): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, stereo, fltp, 173 kb/s (default)
              Stream #0:2: Audio: none, 0 channels
              Stream #0:3[0x0]: Video: mjpeg (Baseline), yuvj420p(pc, bt470bg/unknown/unknown), 160x120, 90k tbr, 90k tbn (attached pic)
            """)!;
        Assert.Equal(new TimeSpan(0, 1, 2, 3, 500), info.Length);
        Assert.Equal(("hevc", 3840, 2160, 29.97, -90, 8, true, 1852), (info.Video!.Codec, info.Video.Width, info.Video.Height, info.Video.Fps, info.Video.Rotation, info.Video.DolbyProfile, info.Video.IsHdr, info.Video.Kbps));
        Assert.Equal(("aac", 44100, "stereo", 173, "eng"), (info.Sound!.Codec, info.Sound.Rate, info.Sound.Channels, info.Sound.Kbps, info.Sound.Language));
        Assert.Equal((3, 1, 1), (info.Cover, info.Sounds.Count, info.Videos.Count));
    }
}
