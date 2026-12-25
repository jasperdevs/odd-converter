using ImageMagick;
using OddConverter.Engine;

namespace OddConverter.Tests;

public sealed class PictureTests(Samples samples)
{
    private string Make(string name, Format target, Options? options = null)
    {
        var job = samples.Convert(name, target, options);
        Assert.True(job.State == State.Done, job.Message?.ToString());
        return Assert.Single(job.Files);
    }

    private static void IsUpright(string path)
    {
        using var picture = new MagickImage(path);
        Assert.True(picture.Width > picture.Height, "it lies on its side");
        Assert.True(picture.Orientation is Orientation.TopLeft or Orientation.Undefined, "other programs would turn it again");
        using var pixels = picture.GetPixels();
        var red = pixels.GetPixel((int)picture.Width / 12, (int)picture.Height / 12).ToColor()!;
        var green = pixels.GetPixel((int)picture.Width * 23 / 24, (int)picture.Height * 23 / 24).ToColor()!;
        Assert.True(red.R > red.G * 2 && green.G > green.R * 1.3, $"{red} {green}");
    }

    [Theory]
    [InlineData("turned.jpg")]
    [InlineData("phone.heic")]
    [InlineData("phone-turned.heic")]
    [InlineData("really-heic.jpg")]
    public void Photos_are_upright(string name)
    {
        foreach (var target in new[] { Formats.Png, Formats.WebP, Formats.Avif, Formats.Tiff })
            IsUpright(Make(name, target));
    }

    [Fact]
    public void Pages_of_a_pdf_are_upright_and_keep_their_photo()
    {
        var job = samples.Convert("pages.pdf", Formats.Png);
        Assert.Equal(3, job.Files.Count);
        IsUpright(job.Files[0]);
        IsUpright(job.Files[1]);
        Assert.Contains("DCTDecode", File.ReadAllText(samples["pages.pdf"], System.Text.Encoding.Latin1), StringComparison.Ordinal);
        Assert.DoesNotContain("TestCamera", File.ReadAllText(samples["pages.pdf"], System.Text.Encoding.Latin1), StringComparison.Ordinal);
    }

    [Fact]
    public void All_ways_a_camera_can_be_held_are_right_in_a_pdf()
    {
        for (ushort turn = 1; turn <= 8; turn++)
        {
            string path = samples[$"turn{turn}.jpg"];
            using (var picture = new MagickImage(samples["photo.jpg"]))
            {
                // The other way around, so that following the note makes it right.
                Action<MagickImage> undo = turn switch
                {
                    2 => one => one.Flop(),
                    3 => one => one.Rotate(180),
                    4 => one => one.Flip(),
                    5 => one => one.Transpose(),
                    6 => one => one.Rotate(-90),
                    7 => one => one.Transverse(),
                    8 => one => one.Rotate(90),
                    _ => _ => { },
                };
                undo(picture);
                var exif = picture.GetExifProfile()!;
                exif.SetValue(ExifTag.Orientation, turn);
                picture.SetProfile(exif);
                picture.Orientation = (Orientation)turn;
                picture.Write(path);
            }

            string pdf = Make($"turn{turn}.jpg", Formats.Pdf);
            File.Copy(pdf, samples[$"turn{turn}.pdf"]);
            IsUpright(Make($"turn{turn}.pdf", Formats.Png));
            IsUpright(Make($"turn{turn}.jpg", Formats.Png));
        }
    }

    [Fact]
    public void Color_profile_stays()
    {
        foreach (var target in new[] { Formats.Png, Formats.WebP, Formats.Avif, Formats.Tiff })
        {
            using var picture = new MagickImage(Make("photo.jpg", target));
            Assert.Contains("Adobe", picture.GetColorProfile()?.Description ?? "", StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Print_colors_become_ordinary_ones()
    {
        using var picture = new MagickImage(Make("print.jpg", Formats.Png));
        Assert.Equal(ColorSpace.sRGB, picture.ColorSpace);
        IsUpright(Make("print.jpg", Formats.WebP));
    }

    [Fact]
    public void Transparency_stays_or_becomes_white()
    {
        foreach (var target in new[] { Formats.WebP, Formats.Avif, Formats.Jxl, Formats.Gif, Formats.Tiff, Formats.Ico })
        {
            using var picture = new MagickImage(Make("clear.png", target));
            using var pixels = picture.GetPixels();
            Assert.Equal(0, pixels.GetPixel(1, 1).ToColor()!.A);
        }

        var job = samples.Convert("clear.png", Formats.Jpg);
        Assert.Contains("white", job.Message!.ToString(), StringComparison.Ordinal);
        using var flat = new MagickImage(job.Files[0]);
        using var white = flat.GetPixels();
        Assert.True(white.GetPixel(1, 1).ToColor()!.R > 64_000);
    }

    /// <summary>With nothing else in its details, the old ones stayed.</summary>
    [Fact]
    public void A_location_is_removed_when_it_is_all_there_is()
    {
        using (var photo = new MagickImage(MagickColors.Teal, 60, 40))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.GPSLatitudeRef, "N");
            exif.SetValue(ExifTag.GPSLatitude, [new Rational(48), new Rational(51), new Rational(30)]);
            photo.SetProfile(exif);
            photo.Write(samples["only-place.jpg"]);
        }

        foreach (var target in new[] { Formats.WebP, Formats.Png, Formats.Jpg })
        {
            using var clean = new MagickImage(Make("only-place.jpg", target, new Options { RemoveLocation = true }));
            Assert.Null(clean.GetExifProfile()?.GetValue(ExifTag.GPSLatitude));
        }
    }

    [Fact]
    public void Location_can_be_removed_and_the_rest_stays()
    {
        foreach (var target in new[] { Formats.WebP, Formats.Png, Formats.Jpg })
        {
            using var kept = new MagickImage(Make("photo.jpg", target == Formats.Jpg ? Formats.Avif : target));
            Assert.NotNull(kept.GetExifProfile()?.GetValue(ExifTag.GPSLatitude));
            using var clean = new MagickImage(Make("photo.jpg", target, new Options { RemoveLocation = true }));
            Assert.Null(clean.GetExifProfile()!.GetValue(ExifTag.GPSLatitude));
            Assert.Null(clean.GetExifProfile()!.GetValue(ExifTag.GPSLongitude));
            Assert.Equal("TestCamera", clean.GetExifProfile()!.GetValue(ExifTag.Make)!.Value);
            using var bare = new MagickImage(Make("photo.jpg", target, new Options { RemoveDetails = true }));
            Assert.Null(bare.GetExifProfile());
            Assert.NotNull(bare.GetColorProfile());
        }
    }

    [Theory]
    [InlineData("photo.jpg"), InlineData("turned.jpg")]
    public void Details_come_out_of_a_jpg_and_the_picture_stays_exactly_the_same(string name)
    {
        // A phone puts a second picture behind the first, with a place of its own.
        byte[] original = File.ReadAllBytes(samples[name]);
        string phone = $"phone-{name}";
        File.WriteAllBytes(samples[phone], [.. original, .. original]);
        using var before = new MagickImage(original);
        foreach (var options in new[] { new Options { RemoveLocation = true, KeepPicture = true }, new Options { RemoveDetails = true, KeepPicture = true } })
        {
            string file = Make(phone, Formats.Jpg, options);
            Assert.True(new FileInfo(file).Length <= original.Length);
            using var after = new MagickImage(file);
            Assert.Equal(before.Signature, after.Signature);
            Assert.Equal(before.Orientation, after.Orientation);
            Assert.NotNull(after.GetColorProfile());
            Assert.Null(after.GetExifProfile()?.GetValue(ExifTag.GPSLatitude));
            Assert.Equal(options.RemoveDetails ? null : "TestCamera", after.GetExifProfile()?.GetValue(ExifTag.Make)?.Value);
            // Not even the numbers are left somewhere in the file.
            Assert.Null(new ExifProfile(File.ReadAllBytes(file)).GetValue(ExifTag.GPSLongitude));
        }
    }

    [Fact]
    public void A_jpg_that_is_put_together_wrongly_is_not_touched_without_a_look()
    {
        byte[] good = File.ReadAllBytes(samples["photo.jpg"]);
        Assert.Null(JpegDetails.Remove([], true));
        Assert.Null(JpegDetails.Remove([0xFF, 0xD8, 0xFF], true));
        for (int length = 2; length < good.Length - 2; length += 97)
            Assert.Null(JpegDetails.Remove(good[..length], false));
        // Whatever is wrong in it, this must neither fail nor run forever.
        var random = new Random(5);
        for (int i = 0; i < 3000; i++)
        {
            byte[] bad = [.. good];
            for (int n = 0; n < 4; n++)
                bad[random.Next(Math.Min(bad.Length, 900))] = (byte)random.Next(256);
            JpegDetails.Remove(bad, i % 2 == 0);
        }
    }

    [Theory]
    [InlineData("turned.jpg"), InlineData("photo.jpg"), InlineData("clear.png")]
    public async Task Small_pictures_stand_upright(string name)
    {
        using var small = new MagickImage(await Preview.SmallAsync(Source.Open(samples[name]), 96, TestContext.Current.CancellationToken));
        using var large = new MagickImage((await Preview.PictureAsync(Source.Open(samples[name]), 1000)).Png);
        Assert.Equal(96u, Math.Max(small.Width, small.Height));
        Assert.Equal((double)large.Width / large.Height, (double)small.Width / small.Height, 0.05);
    }

    [Fact]
    public void Drawings_are_drawn_large_enough()
    {
        using var usual = new MagickImage(Make("drawing.svg", Formats.Png));
        Assert.Equal((1024u, 512u), (usual.Width, usual.Height));
        using var wanted = new MagickImage(Make("drawing.svg", Formats.Png, new Options { MaxPixels = 300 }));
        Assert.Equal((300u, 150u), (wanted.Width, wanted.Height));
    }

    [Fact]
    public void Animations_keep_their_pictures_and_time()
    {
        foreach (var (from, target) in new[] { ("moving.gif", Formats.WebP), ("moving.webp", Formats.Gif) })
        {
            using var frames = new MagickImageCollection(Make(from, target));
            Assert.Equal(6, frames.Count);
            Assert.Equal(1.0, frames.Sum(frame => frame.AnimationDelay / (double)frame.AnimationTicksPerSecond), 2);
        }

        var film = MediaInfo.Read(Make("moving.webp", Formats.Mp4), default);
        Assert.InRange(film.Length.TotalSeconds, 0.9, 1.2);
    }

    [Fact]
    public void Result_fits()
    {
        foreach (var target in new[] { Formats.Jpg, Formats.WebP, Formats.Avif, Formats.Png, Formats.Pdf })
            Assert.InRange(new FileInfo(Make("phone.heic", target, new Options { MaxBytes = 9000 })).Length, 500, 9000);
        var job = samples.Convert("phone.heic", Formats.Jpg, new Options { MaxBytes = 100 });
        Assert.Equal(State.Failed, job.State);
        Assert.Empty(Directory.GetFileSystemEntries(job.Options.Folder!));
    }

    [Fact]
    public void Half_a_photo_is_damaged_and_a_strange_one_is_not()
    {
        using (var noise = new MagickImage("plasma:red-blue", 300, 300) { Quality = 90 })
            noise.Write(samples["noise.jpg"]);
        var whole = File.ReadAllBytes(samples["noise.jpg"]);
        File.WriteAllBytes(samples["half.jpg"], whole[..(whole.Length / 2)]);
        File.WriteAllBytes(samples["no-end.jpg"], whole[..^2]);
        File.WriteAllBytes(samples["strange.jpg"], [.. whole[..^2], 0, 0, 0, .. whole[^2..], 1, 2, 3]);
        foreach (var target in new[] { Formats.Bmp, Formats.Pdf, Formats.WebP })
        {
            Assert.Equal((State.Failed, Problems.Damaged), samples.Convert("half.jpg", target) is var job ? (job.State, job.Message!) : default);
            Make("no-end.jpg", target);
            Make("strange.jpg", target);
        }
    }

    [Fact]
    public async Task A_photo_that_goes_away_does_not_stop_the_pdf()
    {
        File.Copy(samples["photo.jpg"], samples["leaves.jpg"]);
        var options = new Options { Folder = samples.Empty() };
        var jobs = new[] { "photo.jpg", "leaves.jpg", "clear.png" }.Select(name => new Job(Source.Open(samples[name]), Formats.Pdf, options)).ToList();
        File.Delete(samples["leaves.jpg"]);
        await Conversion.RunAsync(jobs, stop: TestContext.Current.CancellationToken);
        Assert.Equal([State.Done, State.Failed, State.Done], jobs.Select(job => job.State));
        Assert.Equal(Problems.Missing, jobs[1].Message);
    }

    [Fact]
    public void Animations_that_stop_say_so()
    {
        using var frames = new MagickImageCollection(samples["moving.gif"]);
        frames.Coalesce();
        foreach (var name in new[] { "moving.avif", "moving.jxl" })
        {
            frames.Write(samples[name]);
            using var there = new MagickImageCollection(samples[name]);
            Assert.True(there.Count > 1, name);
            foreach (var target in new[] { Formats.Gif, Formats.Jpg })
                Assert.Equal(Images.OnlyFirst, samples.Convert(name, target).Message);
        }

        Assert.Null(samples.Convert("clear.avif", Formats.Gif).Message);
        Assert.Null(samples.Convert("clear.jxl", Formats.Gif).Message);
    }

    [Fact]
    public void Pictures_too_large_for_a_format_say_so()
    {
        using (var wide = new MagickImage(MagickColors.Red, 17_000, 4))
            wide.Write(samples["wide.png"]);
        Assert.Equal("WebP can't hold pictures with more than 16383 pixels on a side.", samples.Convert("wide.png", Formats.WebP).Message!.ToString());
        Make("wide.png", Formats.Jpg);
    }

    [Fact]
    public void Icon_has_the_usual_colors_and_fits()
    {
        using var icon = new MagickImage(Make("photo.jpg", Formats.Ico));
        using var usual = new MagickImage(samples["photo.jpg"]);
        usual.TransformColorSpace(ColorProfiles.SRGB);
        using var one = icon.GetPixels();
        using var two = usual.GetPixels();
        var (made, right) = (one.GetPixel(64, 64).ToColor()!, two.GetPixel(80, 60).ToColor()!);
        Assert.InRange(Math.Abs(made.R - right.R) + Math.Abs(made.G - right.G) + Math.Abs(made.B - right.B), 0, 6000);
        Assert.InRange(new FileInfo(Make("phone.heic", Formats.Ico, new Options { MaxBytes = 20_000 })).Length, 1000, 20_000);
        Assert.Equal(State.Failed, samples.Convert("phone.heic", Formats.Ico, new Options { MaxBytes = 500 }).State);
    }

    [Fact]
    public void Icon_has_all_sizes()
    {
        using var icon = new MagickImageCollection(Make("phone.heic", Formats.Ico));
        Assert.Equal([256, 128, 64, 48, 32, 24, 16], icon.Select(one => (int)one.Width));
    }
}
