using System.IO.Compression;
using ImageMagick;
using OddConverter.Engine;

namespace OddConverter.Tests;

/// <summary>Pages of PDFs, and documents.</summary>
public sealed class DocumentTests(Samples samples)
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private Job Make(string name, Format target, Options? options = null)
    {
        var job = samples.Convert(name, target, options);
        Assert.True(job.State == State.Done, $"{name}: {job.Message} {job.Problem}");
        return job;
    }

    private int PagesOf(string pdf)
    {
        var job = new Job(Source.Open(pdf), Formats.Png, new Options { Folder = samples.Empty(), MaxPixels = 50 });
        Conversion.RunAsync([job], stop: Stop).GetAwaiter().GetResult();
        Assert.True(job.State == State.Done, job.Message?.ToString());
        return job.Files.Count;
    }

    /// <summary>It is large, so it is only downloaded on Actions.</summary>
    internal static bool HasPandoc => Documents.IsReady || Environment.GetEnvironmentVariable("CI") is not null;

    [Fact]
    public void Pages_are_read_as_people_write_them()
    {
        Assert.Equal([0, 1, 2, 6], PdfReader.Pages("1-3, 7", 9));
        Assert.Equal([7, 8], PdfReader.Pages("8-", 9));
        Assert.Equal([0, 1], PdfReader.Pages("-2", 9));
        Assert.Equal([2, 1, 0], PdfReader.Pages("3-1", 9));
        Assert.Equal(9, PdfReader.Pages(null, 9).Length);
        foreach (string text in new[] { "0", "a", "1-2-3", "-", "4-12", "10" })
            Assert.Throws<ConversionException>(() => PdfReader.Pages(text, 9));
    }

    [Fact]
    public void Some_pages_are_taken_out_and_turned()
    {
        string file = Make("pages.pdf", Formats.Pdf, new Options { Pages = "3, 1", Edit = new Edit { Turn = 90 } }).Files[0];
        Assert.Equal(2, PagesOf(file));
        File.Copy(file, samples["two.pdf"]);
        using var last = new MagickImage(Make("two.pdf", Formats.Png).Files[1]);
        Assert.True(last.Height > last.Width);
        Assert.Equal(2, Make("pages.pdf", Formats.Jpg, new Options { Pages = "2-3" }).Files.Count);
    }

    [Fact]
    public async Task Pdfs_and_pictures_become_one_pdf()
    {
        var options = new Options { Folder = samples.Empty(), Join = true };
        var jobs = new[] { "pages.pdf", "photo.jpg", "pages.pdf" }.Select((name, i) => new Job(Source.Open(samples[name]), Formats.Pdf, i == 2 ? options with { Pages = "1" } : options)).ToList();
        await Conversion.RunAsync(jobs, stop: Stop);
        Assert.All(jobs, job => Assert.True(job.State == State.Done, job.Message?.ToString() + job.Problem));
        string file = Assert.Single(jobs.SelectMany(job => job.Files).Distinct());
        Assert.Equal(5, PagesOf(file));
        Assert.Equal("pages + 2.pdf", Path.GetFileName(file));
        Assert.Equal("Page 5", jobs[2].Message!.ToString());
    }

    /// <summary>A scan that isn't large to begin with still gets smaller, and what has to fit isn't made a lot smaller than that.</summary>
    [Fact]
    public void A_pdf_of_a_usual_scan_gets_smaller_too()
    {
        using (var scan = new MagickImage("plasma:fractal", 1240, 1754) { Quality = 75, Density = new Density(150) })
            scan.Write(samples["scan.jpg"]);
        File.Copy(Make("scan.jpg", Formats.Pdf, new Options { Quality = Quality.Best }).Files[0], samples["scan.pdf"]);
        var job = Make("scan.pdf", Formats.Pdf, new Options { Quality = Quality.Small });
        Assert.True(job.ResultSize < job.Source.Size * 0.8, $"{job.Source.Size} became {job.ResultSize}");
        long most = job.Source.Size / 2;
        Assert.InRange(Make("scan.pdf", Formats.Pdf, new Options { MaxBytes = most }).ResultSize, most / 2, most);
    }

    [Fact]
    public void A_pdf_of_large_photos_gets_much_smaller_and_looks_the_same()
    {
        using (var photo = new MagickImage("plasma:fractal", 2600, 1900) { Quality = 97 })
        {
            photo.Write(samples["huge.jpg"]);
            photo.Write(samples["huge.png"]);
        }

        foreach (string name in new[] { "huge.jpg", "huge.png" })
        {
            string pdf = Path.ChangeExtension(name, null) + name[^3..] + ".pdf";
            File.Copy(Make(name, Formats.Pdf, new Options { Quality = Quality.Best }).Files[0], samples[pdf]);
            var job = Make(pdf, Formats.Pdf, new Options { Quality = Quality.Small });
            Assert.True(job.ResultSize * 3 < job.Source.Size, $"{name}: {job.Source.Size} became {job.ResultSize}");
            using var before = new MagickImage(Make(pdf, Formats.Png, new Options { MaxPixels = 400 }).Files[0]);
            File.Copy(job.Files[0], samples["small-" + pdf]);
            using var after = new MagickImage(Make("small-" + pdf, Formats.Png, new Options { MaxPixels = 400 }).Files[0]);
            Assert.True(before.Compare(after, ErrorMetric.RootMeanSquared) < 0.03);

            long most = job.Source.Size / 8;
            Assert.True(Make(pdf, Formats.Pdf, new Options { MaxBytes = most }).ResultSize <= most);
        }
    }

    /// <summary>A small Word file with what most of them have: headings, a table, a list, and letters of other languages.</summary>
    private string Word(string name)
    {
        if (File.Exists(samples[name]))
            return name;
        using var zip = ZipFile.Open(samples[name], ZipArchiveMode.Create);
        void Add(string path, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open());
            writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + text);
        }

        const string Main = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        static string Line(string text, string style = "") => $"<w:p>{(style.Length == 0 ? "" : $"""<w:pPr><w:pStyle w:val="{style}"/></w:pPr>""")}<w:r><w:t>{text}</w:t></w:r></w:p>";
        static string Cell(string text) => $"""<w:tc><w:tcPr><w:tcW w:w="3000" w:type="dxa"/></w:tcPr>{Line(text)}</w:tc>""";
        Add("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/></Types>""");
        Add("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        Add("word/_rels/document.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
        Add("word/styles.xml", $"""<w:styles xmlns:w="{Main}"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Arial" w:hAnsi="Arial" w:cs="Arial"/><w:sz w:val="22"/></w:rPr></w:rPrDefault></w:docDefaults><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/></w:style><w:style w:type="paragraph" w:styleId="Heading1"><w:name w:val="heading 1"/><w:basedOn w:val="Normal"/><w:pPr><w:outlineLvl w:val="0"/></w:pPr><w:rPr><w:b/><w:sz w:val="36"/></w:rPr></w:style></w:styles>""");
        Add("word/document.xml", $"""<w:document xmlns:w="{Main}"><w:body>{Line("Quarterly report", "Heading1")}{Line("Größe, Żółć, Привет, Ελλάδα")}<w:tbl><w:tblPr><w:tblW w:w="6000" w:type="dxa"/></w:tblPr><w:tblGrid><w:gridCol w:w="3000"/><w:gridCol w:w="3000"/></w:tblGrid><w:tr>{Cell("Left")}{Cell("Right")}</w:tr></w:tbl>{string.Concat(Enumerable.Range(1, 90).Select(i => Line($"Paragraph {i}")))}<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440"/></w:sectPr></w:body></w:document>""");
        return name;
    }

    [Fact]
    public void Word_becomes_a_pdf_with_real_text()
    {
        File.Copy(Make(Word("report.docx"), Formats.Pdf).Files[0], samples["report.pdf"]);
        string text = File.ReadAllText(Make("report.pdf", Formats.Text).Files[0]);
        foreach (string part in new[] { "Quarterly report", "Größe, Żółć, Привет, Ελλάδα", "Left", "Right", "Paragraph 90" })
            Assert.Contains(part, text, StringComparison.Ordinal);
        Assert.InRange(PagesOf(samples["report.pdf"]), 2, 4);
    }

    [Fact]
    public void A_damaged_word_file_is_said()
    {
        File.WriteAllText(samples["broken.docx"], "nothing");
        Assert.Equal(Problems.Damaged, Assert.Throws<ConversionException>(() => Source.Open(samples["broken.docx"])).Reason);
        File.WriteAllText(samples["cut.docx"], "PK\x03\x04 and then nothing that makes sense");
        var job = samples.Convert("cut.docx", Formats.Pdf);
        Assert.Equal((State.Failed, Problems.Damaged), (job.State, job.Message));
    }

    [Fact]
    public void Documents_become_each_other()
    {
        Assert.SkipUnless(HasPandoc, "Pandoc is not here.");
        Word("around.docx");
        foreach (var target in Formats.TargetsOf(Source.Open(samples["around.docx"])))
        {
            var job = Make("around.docx", target);
            string back = "back" + target.Extension;
            File.Copy(job.Files[0], samples[back]);
            foreach (var again in Formats.TargetsOf(Source.Open(samples[back])).Where(format => format != target && (format == Formats.Text || format == Formats.Docx || format == Formats.Pdf)))
            {
                var second = Make(back, again);
                if (again == Formats.Text)
                    Assert.Contains("Größe, Żółć, Привет, Ελλάδα", File.ReadAllText(second.Files[0]), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Pictures_in_a_document_come_along()
    {
        Assert.SkipUnless(HasPandoc, "Pandoc is not here.");
        File.WriteAllText(samples["with.md"], "# Trip\n\n![Sea](photo.jpg)\n");
        File.Copy(Make("with.md", Formats.Docx).Files[0], samples["with.docx"]);
        var job = Make("with.docx", Formats.Markdown);
        Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(job.Files[0])!, "*.jpg", SearchOption.AllDirectories));
        Assert.Contains("base64", File.ReadAllText(Make("with.docx", Formats.Html).Files[0]), StringComparison.Ordinal);
        Assert.True(Make("with.md", Formats.Pdf).ResultSize > 5000);
    }
}
