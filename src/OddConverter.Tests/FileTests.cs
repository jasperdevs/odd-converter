using System.Text.Json.Nodes;
using OddConverter.Engine;

namespace OddConverter.Tests;

/// <summary>Nothing may ever be lost, and every problem has a reason.</summary>
public sealed class FileTests(Samples samples)
{
    [Fact]
    public void Nothing_is_overwritten_and_dates_stay()
    {
        string folder = samples.Empty();
        var day = new DateTime(2020, 5, 17, 10, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(samples["clear.png"], day);
        var first = samples.Convert("clear.png", Formats.WebP, new Options { Folder = folder }).Files[0];
        var second = samples.Convert("clear.png", Formats.WebP, new Options { Folder = folder }).Files[0];
        Assert.Equal(("clear.webp", "clear (2).webp"), (Path.GetFileName(first), Path.GetFileName(second)));
        Assert.Equal(day, File.GetLastWriteTimeUtc(second));
        Assert.Equal(2, Directory.GetFileSystemEntries(folder).Length);
        Assert.Equal((FileAttributes)0, File.GetAttributes(first) & FileAttributes.Hidden);
    }

    [Fact]
    public async Task Folders_stay_folders()
    {
        string from = samples.Empty(), to = samples.Empty();
        Directory.CreateDirectory(Path.Combine(from, "below", ".hidden"));
        File.Copy(samples["photo.jpg"], Path.Combine(from, "a.jpg"));
        File.Copy(samples["photo.jpg"], Path.Combine(from, "below", "b.jpg"));
        File.WriteAllText(Path.Combine(from, "notes.txt"), "not a picture");
        var found = Source.Find([from]).ToList();
        Assert.Equal(["a.jpg", "b.jpg"], found.Select(source => source.Name).Order());
        var jobs = found.Select(source => new Job(source, Formats.Png, new Options { Folder = to })).ToList();
        await Conversion.RunAsync(jobs, stop: TestContext.Current.CancellationToken);
        string name = Path.GetFileName(from);
        Assert.True(File.Exists(Path.Combine(to, name, "a.png")));
        Assert.True(File.Exists(Path.Combine(to, name, "below", "b.png")));
    }

    [Fact]
    public async Task Every_problem_has_a_reason_and_stops_nothing()
    {
        string folder = samples.Empty();
        string At(string name, byte[] bytes) { string path = Path.Combine(folder, name); File.WriteAllBytes(path, bytes); return path; }
        var good = File.ReadAllBytes(samples["photo.jpg"]);
        string[] paths = [At("empty.jpg", []), At("wrong.jpg", [1, 2, 3, 4, 5]), At("unknown.xyz", [1, 2, 3]), Path.Combine(folder, "gone.jpg"), At("cut.jpg", good[..200]), At("good.jpg", good)];
        var reasons = new Dictionary<string, Message>();
        var jobs = Source.Find(paths, (path, reason) => reasons[Path.GetFileName(path)] = reason).Select(source => new Job(source, Formats.Png, new Options())).ToList();
        Assert.Equal((Problems.Empty, Problems.Damaged, Problems.Unknown, Problems.Missing), (reasons["empty.jpg"], reasons["wrong.jpg"], reasons["unknown.xyz"], reasons["gone.jpg"]));
        await Conversion.RunAsync(jobs, stop: TestContext.Current.CancellationToken);
        Assert.Equal([State.Failed, State.Done], jobs.Select(job => job.State));
        Assert.Equal(Problems.Damaged, jobs[0].Message);
    }

    [Fact]
    public void Scripts_for_the_picture_library_are_not_run()
    {
        File.WriteAllText(samples["evil.svg"], """<?xml version="1.0"?><svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="20" height="20"><image xlink:href="http://127.0.0.1:9/x.png" width="20" height="20"/></svg>""");
        Assert.Equal(State.Done, samples.Convert("evil.svg", Formats.Png).State);
        File.WriteAllText(samples["evil.jpg"], "push graphic-context\nviewbox 0 0 10 10\nimage over 0,0 0,0 'https://127.0.0.1/x'\npop graphic-context");
        Assert.Throws<ConversionException>(() => Source.Open(samples["evil.jpg"]));
    }

    [Fact]
    public async Task Stopping_leaves_nothing_behind()
    {
        string folder = samples.Empty();
        using var stopping = new CancellationTokenSource();
        var jobs = Enumerable.Range(0, 5).Select(_ => new Job(Source.Open(samples["large.mkv"]), Formats.WebM, new Options { Folder = folder, Quality = Quality.Best, Codec = VideoCodec.Av1 })).ToList();
        await Conversion.RunAsync(jobs, job => { if (job.Progress > 0.05) stopping.Cancel(); }, stop: stopping.Token);
        Assert.All(jobs, job => Assert.Equal(State.Stopped, job.State));
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public void What_a_crash_left_is_cleaned_up()
    {
        string folder = samples.Empty(), lists = samples.Empty(), left = Directory.CreateDirectory(Path.Combine(folder, ".oddconverter-old")).FullName, mine = Path.Combine(folder, "mine.txt");
        File.WriteAllText(mine, "keep");
        File.WriteAllLines(Path.Combine(lists, "999999999.unfinished"), [left, mine]);
        Unfinished.CleanUp(lists);
        Assert.False(Directory.Exists(left));
        Assert.True(File.Exists(mine));
    }

    [Fact]
    public async Task Hundreds_of_files_at_once()
    {
        string from = samples.Empty();
        for (int i = 0; i < 300; i++)
            File.Copy(samples["photo.jpg"], Path.Combine(from, $"{i}.jpg"));
        var jobs = Source.Find([from]).Select(source => new Job(source, Formats.WebP, new Options())).ToList();
        await Conversion.RunAsync(jobs, stop: TestContext.Current.CancellationToken);
        Assert.Equal(300, jobs.Count(job => job.State == State.Done));
        Assert.Equal(300, Directory.GetFiles(from, "*.webp").Length);
    }

    // Tables and data

    [Fact]
    public void Values_stay_what_they_are()
    {
        var rows = JsonNode.Parse(File.ReadAllText(samples.Convert("people.csv", Formats.Json).Files[0]))!.AsArray();
        Assert.Equal(("Müller", "01234", "12.5"), ((string?)rows[0]!["Name"], (string?)rows[0]!["Zip"], rows[0]!["Price"]!.ToJsonString()));
        Assert.Equal(("a;\"b\"", "12345678901234567890"), ((string?)rows[1]!["Name"], (string?)rows[1]!["Zip"]));
        // There and back again, through Excel.
        string csv = File.ReadAllText(samples.Convert("people.xlsx", Formats.Csv).Files[0]);
        Assert.Contains("Müller,01234,12.5,2026-01-31\r\n\"a;\"\"b\"\"\",12345678901234567890,-3,", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_too_long_for_Excel_is_not_cut_in_silence()
    {
        File.WriteAllText(samples["long.csv"], "a,b\n1," + new string('x', 40_000) + "\n");
        Assert.Contains("cut", samples.Convert("long.csv", Formats.Xlsx).Message!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Data_stays_the_same_through_every_format()
    {
        File.Copy(samples.Convert("settings.json", Formats.Yaml).Files[0], samples["again.yaml"]);
        File.Copy(samples.Convert("again.yaml", Formats.Toml).Files[0], samples["again.toml"]);
        string back = samples.Convert("again.toml", Formats.Json).Files[0];
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(samples["settings.json"])), JsonNode.Parse(File.ReadAllText(back))), File.ReadAllText(back));
        var yaml = JsonNode.Parse(File.ReadAllText(samples.Convert("settings.yaml", Formats.Json).Files[0]))!;
        Assert.Equal(("no", 8080, "1.10", 1, 2), ((string?)yaml["no"], (int)yaml["port"]!, (string?)yaml["version"], (int)yaml["more"]!["q"]!, (int)yaml["more"]!["r"]!));
    }

    [Theory]
    [InlineData("a,b\n1,\"x\ny\"\n", 2, 2)]
    [InlineData("a\tb\tc\n", 1, 3)]
    [InlineData("sep=|\na|b\n", 1, 2)]
    [InlineData("a,b,,\n,,,\n1,2,,\n,,,\n", 3, 2)]
    [InlineData("one\ntwo", 2, 1)]
    public void Reads_all_kinds_of_csv(string text, int rows, int columns)
    {
        var table = Tables.ParseText(text, null);
        Assert.Equal((rows, columns), (table.Count, table[0].Length));
    }

    [Fact]
    public void Mistakes_have_a_line()
    {
        File.WriteAllText(samples["broken.json"], "{\n\"a\": 1,\n\"b\": oops\n}");
        Assert.Equal("There is a mistake in line 3.", samples.Convert("broken.json", Formats.Yaml).Message!.ToString());
    }

    [Theory]
    [InlineData("10 MB", 10_000_000)]
    [InlineData("500kb", 500_000)]
    [InlineData("8", 8_000_000)]
    [InlineData("1,5 GB", 1_500_000_000)]
    public void Reads_sizes(string text, long bytes) => Assert.Equal(bytes, ByteSize.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("lots")]
    [InlineData("-5")]
    [InlineData("0")]
    public void Refuses_what_is_no_size(string text) => Assert.Null(ByteSize.Parse(text));

    // The command line

    [Fact]
    public async Task Command_line_converts_and_tells()
    {
        string folder = samples.Empty();
        async Task<(int Code, string Out, string Errors)> Run(params string[] arguments)
        {
            var (output, errors) = (new StringWriter(), new StringWriter());
            int code = await CommandLine.RunAsync(arguments, output, errors, false, default);
            return (code, output.ToString(), errors.ToString());
        }

        var good = await Run(samples["photo.jpg"], samples["clear.png"], "--to", "webp", "--out", folder, "--size=50");
        Assert.Equal((0, ""), (good.Code, good.Errors));
        Assert.True(File.Exists(Path.Combine(folder, "photo.webp")));
        Assert.Equal(1, (await Run(samples["photo.jpg"], samples["nothing.jpg"], "--out", folder)).Code);
        Assert.Equal(2, (await Run(samples["photo.jpg"], "--to", "docx")).Code);
        Assert.Equal(2, (await Run(samples["photo.jpg"], "--oops")).Code);
        Assert.Equal(2, (await Run("--quality")).Code);
        Assert.Contains("HEIC", (await Run("--formats")).Out, StringComparison.Ordinal);
        Assert.Matches(@"^OddConverter \d+\.\d+\.\d+", (await Run("--version")).Out);
    }
}
