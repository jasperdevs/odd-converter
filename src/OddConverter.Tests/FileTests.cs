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

    [Fact]
    public async Task Broken_files_in_a_folder_are_named_and_other_kinds_are_not()
    {
        string folder = samples.Empty();
        void Put(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(folder, name), bytes);
        Put("empty.jpg", []);
        Put("garbage.png", [1, 2, 3, 4, 5]);
        Put("locked.jpg", File.ReadAllBytes(samples["photo.jpg"]));
        Put("good.jpg", File.ReadAllBytes(samples["photo.jpg"]));
        Put("notes.txt", [1, 2, 3]);
        Put("letter.docx", "PK\x03\x04"u8.ToArray());
        Put("script.ts", "export const x: number = 1;\n"u8.ToArray());
        Put("._good.jpg", [0, 5, 0x16, 7, 0]);
        using var held = new FileStream(Path.Combine(folder, "locked.jpg"), FileMode.Open, FileAccess.Read, FileShare.None);
        var left = new Dictionary<string, Message>();
        var found = Source.Find([folder], (path, reason) => left[Path.GetFileName(path)] = reason).ToList();
        string[] expected = OperatingSystem.IsWindows() ? ["empty.jpg", "garbage.png", "locked.jpg"] : ["empty.jpg", "garbage.png"];
        Assert.Equal(expected, left.Keys.Order());
        Assert.Contains("good.jpg", found.Select(source => source.Name));
        var (code, _, errors) = await Run(folder, "--to", "webp", "--out", samples.Empty());
        Assert.Equal(1, code);
        Assert.Contains("empty.jpg: The file is empty.", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Waits_for_a_virus_scanner()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string folder = samples.Empty();
        foreach (var extension in new[] { "", ".txt" })
        {
            using var file = new SafeFile(folder, extension);
            string inside = extension.Length == 0 ? Path.Combine(file.Path, "page.txt") : file.Path;
            File.WriteAllText(inside, "x");
            var scanner = new FileStream(inside, FileMode.Open, FileAccess.Read, FileShare.Read);
            var done = Task.Run(async () => { await Task.Delay(700); scanner.Dispose(); });
            Assert.True(Path.Exists(file.Keep("result", extension)));
            await done;
        }

        using var stopping = new CancellationTokenSource(300);
        using var other = new SafeFile(folder, ".txt");
        using var held = new FileStream(other.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.ThrowsAny<OperationCanceledException>(() => other.Keep("other", ".txt", stop: stopping.Token));
    }

    [Fact]
    public void Temporary_folders_of_a_crash_are_deleted_after_a_day()
    {
        string folder = samples.Empty();
        string Make(string name, int days) { string path = Directory.CreateDirectory(Path.Combine(folder, name)).FullName; File.WriteAllText(Path.Combine(path, "a"), ""); Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days)); return path; }
        string old = Make("oddconverter-999999999-abc", 2);
        string[] others = [Make("oddconverter-999999999-new", 0), Make($"oddconverter-{Environment.ProcessId}-abc", 2), Make("oddconverter-tests-abc", 2)];
        Unfinished.DeleteTemporary(folder);
        Assert.False(Directory.Exists(old));
        Assert.All(others, other => Assert.True(Directory.Exists(other)));
    }

    [Fact]
    public void The_command_line_uses_the_folder_of_the_portable_app()
    {
        string root = samples.Empty(), current = Directory.CreateDirectory(Path.Combine(root, "current")).FullName;
        Assert.Null(DataFolder.BesidePortable(current));
        File.WriteAllText(Path.Combine(root, ".portable"), "");
        Assert.Equal(Path.Combine(root, "OddConverter Data"), DataFolder.BesidePortable(current + Path.DirectorySeparatorChar));
        Assert.Null(DataFolder.BesidePortable(root));
        string? before = Environment.GetEnvironmentVariable("ODDCONVERTER_DATA");
        Environment.SetEnvironmentVariable("ODDCONVERTER_DATA", root);
        Assert.Equal(root, DataFolder.Find());
        Environment.SetEnvironmentVariable("ODDCONVERTER_DATA", before);
    }

    [Fact]
    public async Task A_silent_server_does_not_stop_everything()
    {
        using var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        string address = $"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/";
        await Assert.ThrowsAsync<HttpRequestException>(() => Ffmpeg.FetchAsync(address, new MemoryStream(), 1, TimeSpan.FromSeconds(0.5), null, TestContext.Current.CancellationToken));
    }

    // Tables and data

    [Fact]
    public void Small_and_exact_numbers_stay()
    {
        File.WriteAllText(samples["numbers.json"], """[{"a":6.62607015e-34,"b":1.23456e-26,"c":1.23456789012345e-19,"d":2.50,"e":1e5,"f":1.602176634e-19}]""");
        Assert.Equal("6.62607015E-34,1.23456E-26,1.23456789012345E-19,2.50,100000,0.0000000000000000001602176634", File.ReadAllLines(samples.Convert("numbers.json", Formats.Csv).Files[0])[1]);
        File.Copy(samples.Convert("numbers.json", Formats.Xlsx).Files[0], samples["numbers.xlsx"]);
        var row = JsonNode.Parse(File.ReadAllText(samples.Convert("numbers.xlsx", Formats.Json).Files[0]))![0]!;
        Assert.Equal((6.62607015e-34, 1.23456e-26, 1.23456789012345e-19), ((double)row["a"]!, (double)row["b"]!, (double)row["c"]!));
    }

    [Fact]
    public void Text_keeps_every_letter_through_every_format()
    {
        string[] hard = ["a\u2028b", "a\u2029b", "a\u0085b", "a\r\nb", "a\rb", "a\nb", "a\n", "a\n\n", "\na", " a\nb", "a \nb", "a\n b\nc", "\ta\n\tb", "a\tb", "a\fb", "\u0001", "\n", " ", "a ", "'\"\\", "# a", "- a", "a: b", "a #b", "\uFEFFa", "😀\n😀", "😀\r", "...", "---", "a\n---\nb", "a\n...\n", "01234", "null", "~", "=", "<<", "!a", "&a", "*a", "%a", "@a", "`a", "{a", "[a", "\"\"\"", "'''", "a\n\nb\n"];
        var random = new Random(5);
        string letters = "ab \n\r\t:#-'\"\\\u2028\u0085é[]{},&*!|>%@`0.";
        var data = new JsonObject { ["list"] = new JsonArray([.. hard.Select(text => (JsonNode)text), .. Enumerable.Range(0, 3000).Select(_ => (JsonNode)new string(random.GetItems<char>(letters, random.Next(1, 9))))]) };
        foreach (var text in hard)
            data["key" + text] = text;
        File.WriteAllText(samples["letters.json"], data.ToJsonString());
        foreach (var target in new[] { Formats.Yaml, Formats.Toml })
        {
            var made = samples.Convert("letters.json", target);
            Assert.True(made is { State: State.Done, Message: null }, made.Message?.ToString());
            File.Copy(made.Files[0], samples["letters" + target.Extension]);
            var back = JsonNode.Parse(File.ReadAllText(samples.Convert("letters" + target.Extension, Formats.Json).Files[0]))!;
            for (int i = 0; i < data["list"]!.AsArray().Count; i++)
                Assert.Equal(data["list"]![i]!.ToJsonString(), back["list"]![i]!.ToJsonString());
            Assert.True(JsonNode.DeepEquals(data, back), target.Name);
        }
    }

    [Fact]
    public void What_Toml_can_not_hold_is_said()
    {
        File.WriteAllText(samples["nothing.json"], """{"a":null,"b":1}""");
        File.WriteAllText(samples["huge.json"], """{"a":12345678901234567890,"b":1.5}""");
        var job = samples.Convert("nothing.json", Formats.Toml);
        Assert.Equal((true, "TOML can't hold empty values, so they were left out."), (job.Message!.IsLoss, job.Message.Text));
        job = samples.Convert("huge.json", Formats.Toml);
        Assert.Contains("became text", job.Message!.Text, StringComparison.Ordinal);
        Assert.Contains("a = \"12345678901234567890\"", File.ReadAllText(job.Files[0]), StringComparison.Ordinal);
    }

    [Fact]
    public void Letters_are_read_or_doubted()
    {
        const string Text = "Имя,Город\r\nАнна,Москва\r\n";
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        File.WriteAllBytes(samples["utf16.csv"], System.Text.Encoding.Unicode.GetBytes(Text));
        File.WriteAllBytes(samples["utf16be.csv"], System.Text.Encoding.BigEndianUnicode.GetBytes(Text));
        foreach (var name in new[] { "utf16.csv", "utf16be.csv" })
        {
            var job = samples.Convert(name, Formats.Tsv);
            Assert.Null(job.Message);
            Assert.Contains("Анна\tМосква", File.ReadAllText(job.Files[0]), StringComparison.Ordinal);
        }

        File.WriteAllBytes(samples["old.csv"], System.Text.Encoding.GetEncoding(1251).GetBytes(Text));
        Assert.Equal(Problems.LettersGuessed, samples.Convert("old.csv", Formats.Tsv).Message);
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("ru-RU");
            Assert.Equal(Text, Texts.Decode(File.ReadAllBytes(samples["old.csv"]), out _));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }

        File.WriteAllBytes(samples["nul.csv"], [0]);
        Assert.Throws<ConversionException>(() => Source.Open(samples["nul.csv"]));
    }

    [Fact]
    public void Nothing_in_a_table_is_lost_in_silence()
    {
        File.WriteAllText(samples["open.csv"], "a,b\n1,\"x\n2,y\n3,z\n");
        Assert.Contains("never closed", samples.Convert("open.csv", Formats.Json).Message!.Text, StringComparison.Ordinal);
        File.WriteAllText(samples["same.json"], """[{"a.b":1,"a":{"b":2}}]""");
        Assert.Equal(["a.b,a.b (2)", "1,2"], File.ReadAllLines(samples.Convert("same.json", Formats.Csv).Files[0]));
        File.WriteAllText(samples["zip.yaml"], "zip: 01234\n");
        Assert.Contains("\"01234\"", File.ReadAllText(samples.Convert("zip.yaml", Formats.Json).Files[0]), StringComparison.Ordinal);
    }

    [Fact]
    public void Too_large_is_refused_where_nothing_gets_smaller()
    {
        foreach (var (name, target) in new[] { ("people.csv", Formats.Xlsx), ("settings.json", Formats.Yaml), ("page.md", Formats.Html), ("words.srt", Formats.Vtt) })
        {
            var job = samples.Convert(name, target, new Options { MaxBytes = 20 });
            Assert.Equal((State.Failed, "It would be {0}, and it can't get smaller."), (job.State, job.Message!.Text));
            Assert.Empty(Directory.GetFileSystemEntries(job.Options.Folder!));
        }
    }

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
        var table = Tables.ParseText(text, null, out _);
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
    [InlineData("1,500KB", 1_500_000)]
    [InlineData("0,125 MB", 125_000)]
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
        var good = await Run(samples["photo.jpg"], samples["clear.png"], "--to", "webp", "--out", folder, "--size=50");
        Assert.Equal((0, ""), (good.Code, good.Errors));
        Assert.True(File.Exists(Path.Combine(folder, "photo.webp")));
        Assert.Equal(1, (await Run(samples["photo.jpg"], samples["nothing.jpg"], "--out", folder)).Code);
        Assert.Equal(2, (await Run(samples["photo.jpg"], "--to", "docx")).Code);
        Assert.Equal(2, (await Run(samples["photo.jpg"], "--oops")).Code);
        Assert.Equal(2, (await Run("--quality")).Code);
        Assert.Equal(2, (await Run(samples["photo.jpg"], "-to", "webp")).Code);
        Assert.Equal((2, "--out needs a value."), ((await Run(samples["photo.jpg"], "--out=")) is var empty ? empty.Code : 0, empty.Errors.Trim()));
        Assert.Equal(1, (await Run("", samples["clear.png"], "--to", "jpg", "--out", folder)).Code);
        Assert.True(File.Exists(Path.Combine(folder, "clear.jpg")));
        File.WriteAllText(samples["lost.json"], """{"a":null,"b":1}""");
        var quiet = await Run(samples["lost.json"], samples["clear.webp"], "--to", "toml", "--quiet", "--out", folder);
        Assert.Contains("left out", quiet.Errors, StringComparison.Ordinal);
        Assert.Equal((0, "", ""), await Run(samples["clear.png"], "--to", "jpg", "--quiet", "--out", folder));
        Assert.Contains("HEIC", (await Run("--formats")).Out, StringComparison.Ordinal);
        Assert.Matches(@"^OddConverter \d+\.\d+\.\d+", (await Run("--version")).Out);
    }

    private static async Task<(int Code, string Out, string Errors)> Run(params string[] arguments)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        int code = await CommandLine.RunAsync(arguments, output, errors, false, default);
        return (code, output.ToString(), errors.ToString());
    }
}
