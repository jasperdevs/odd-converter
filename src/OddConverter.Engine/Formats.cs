namespace OddConverter.Engine;

public enum Kind { Picture, Video, Sound, Subtitles, Document, Table, Data }

/// <summary>A kind of file: what it is called, what its names end in, and whether OddConverter can make one.</summary>
public sealed record Format(string Id, Kind Kind, string Name, string[] Extensions, bool Writes = false)
{
    public string Extension => "." + Extensions[0];
    public override string ToString() => Name;
}

/// <summary>Every format there is, and what each can become.</summary>
public static class Formats
{
    public static readonly Format
        // Pictures
        Jpg = new("jpg", Kind.Picture, "JPG", ["jpg", "jpeg", "jpe", "jfif"], true),
        Png = new("png", Kind.Picture, "PNG", ["png", "apng"], true),
        WebP = new("webp", Kind.Picture, "WebP", ["webp"], true),
        Avif = new("avif", Kind.Picture, "AVIF", ["avif", "avifs"], true),
        Jxl = new("jxl", Kind.Picture, "JPEG XL", ["jxl"], true),
        Gif = new("gif", Kind.Picture, "GIF", ["gif"], true),
        Tiff = new("tiff", Kind.Picture, "TIFF", ["tiff", "tif"], true),
        Bmp = new("bmp", Kind.Picture, "BMP", ["bmp", "dib"], true),
        Ico = new("ico", Kind.Picture, "ICO", ["ico"], true),
        Heic = new("heic", Kind.Picture, "HEIC", ["heic", "heif", "hif"]),
        Svg = new("svg", Kind.Picture, "SVG", ["svg", "svgz"]),
        Psd = new("psd", Kind.Picture, "PSD", ["psd", "psb"]),
        Tga = new("tga", Kind.Picture, "TGA", ["tga"]),
        Jp2 = new("jp2", Kind.Picture, "JPEG 2000", ["jp2", "j2k", "jpf", "j2c"]),
        Qoi = new("qoi", Kind.Picture, "QOI", ["qoi"]),
        Dds = new("dds", Kind.Picture, "DDS", ["dds"]),
        Raw = new("raw", Kind.Picture, "RAW", ["dng", "cr2", "cr3", "crw", "nef", "nrw", "arw", "srf", "sr2", "orf", "rw2", "raf", "pef", "srw", "x3f", "3fr", "erf", "kdc", "mrw", "mos", "iiq", "dcr", "mef", "rwl"]),

        // Video
        Mp4 = new("mp4", Kind.Video, "MP4", ["mp4", "m4v"], true),
        Mov = new("mov", Kind.Video, "MOV", ["mov", "qt"], true),
        Mkv = new("mkv", Kind.Video, "MKV", ["mkv"], true),
        WebM = new("webm", Kind.Video, "WebM", ["webm"], true),
        Avi = new("avi", Kind.Video, "AVI", ["avi"]),
        Wmv = new("wmv", Kind.Video, "WMV", ["wmv", "asf"]),
        Flv = new("flv", Kind.Video, "FLV", ["flv", "f4v"]),
        Mpeg = new("mpg", Kind.Video, "MPEG", ["mpg", "mpeg", "vob", "m2v"]),
        Ts = new("ts", Kind.Video, "TS", ["mts", "m2ts", "ts"]),
        ThreeGp = new("3gp", Kind.Video, "3GP", ["3gp", "3g2"]),
        Ogv = new("ogv", Kind.Video, "OGV", ["ogv"]),
        Mxf = new("mxf", Kind.Video, "MXF", ["mxf"]),

        // Sound
        Mp3 = new("mp3", Kind.Sound, "MP3", ["mp3"], true),
        M4a = new("m4a", Kind.Sound, "M4A", ["m4a", "m4b", "m4r"], true),
        Wav = new("wav", Kind.Sound, "WAV", ["wav"], true),
        Flac = new("flac", Kind.Sound, "FLAC", ["flac"], true),
        Ogg = new("ogg", Kind.Sound, "OGG", ["ogg", "oga"], true),
        Opus = new("opus", Kind.Sound, "Opus", ["opus"], true),
        Aiff = new("aiff", Kind.Sound, "AIFF", ["aiff", "aif", "aifc"], true),
        Aac = new("aac", Kind.Sound, "AAC", ["aac"]),
        Wma = new("wma", Kind.Sound, "WMA", ["wma"]),
        Amr = new("amr", Kind.Sound, "AMR", ["amr"]),
        Ac3 = new("ac3", Kind.Sound, "AC-3", ["ac3", "eac3", "dts"]),
        Ape = new("ape", Kind.Sound, "APE", ["ape"]),
        WavPack = new("wv", Kind.Sound, "WavPack", ["wv"]),
        Caf = new("caf", Kind.Sound, "CAF", ["caf"]),
        Mka = new("mka", Kind.Sound, "MKA", ["mka"]),

        // Subtitles
        Srt = new("srt", Kind.Subtitles, "SRT", ["srt"], true),
        Vtt = new("vtt", Kind.Subtitles, "VTT", ["vtt"], true),
        Ass = new("ass", Kind.Subtitles, "ASS", ["ass", "ssa"], true),

        // Documents, tables and data
        Pdf = new("pdf", Kind.Document, "PDF", ["pdf"], true),
        Docx = new("docx", Kind.Document, "Word", ["docx", "docm", "dotx"], true),
        Doc = new("doc", Kind.Document, "Word 97", ["doc"]),
        Odt = new("odt", Kind.Document, "OpenDocument", ["odt"], true),
        Rtf = new("rtf", Kind.Document, "RTF", ["rtf"], true),
        Epub = new("epub", Kind.Document, "EPUB", ["epub"], true),
        Pptx = new("pptx", Kind.Document, "PowerPoint", ["pptx", "ppsx"]),
        Ppt = new("ppt", Kind.Document, "PowerPoint 97", ["ppt", "pps"]),
        Odp = new("odp", Kind.Document, "OpenDocument", ["odp"]),
        Markdown = new("md", Kind.Document, "Markdown", ["md", "markdown"], true),
        Html = new("html", Kind.Document, "HTML", ["html", "htm"], true),
        Text = new("txt", Kind.Document, "Text", ["txt"], true),
        Xlsx = new("xlsx", Kind.Table, "Excel", ["xlsx", "xlsm"], true),
        Xls = new("xls", Kind.Table, "Excel 97", ["xls", "xlsb"]),
        Csv = new("csv", Kind.Table, "CSV", ["csv"], true),
        Tsv = new("tsv", Kind.Table, "TSV", ["tsv", "tab"], true),
        Json = new("json", Kind.Data, "JSON", ["json"], true),
        Yaml = new("yaml", Kind.Data, "YAML", ["yaml", "yml"], true),
        Toml = new("toml", Kind.Data, "TOML", ["toml"], true);

    public static IReadOnlyList<Format> All { get; } =
    [
        Jpg, Png, WebP, Avif, Jxl, Gif, Tiff, Bmp, Ico, Heic, Svg, Psd, Tga, Jp2, Qoi, Dds, Raw,
        Mp4, Mov, Mkv, WebM, Avi, Wmv, Flv, Mpeg, Ts, ThreeGp, Ogv, Mxf,
        Mp3, M4a, Wav, Flac, Ogg, Opus, Aiff, Aac, Wma, Amr, Ac3, Ape, WavPack, Caf, Mka,
        Srt, Vtt, Ass, Pdf, Docx, Doc, Odt, Rtf, Epub, Pptx, Ppt, Odp, Markdown, Html, Text, Xlsx, Xls, Csv, Tsv, Json, Yaml, Toml,
    ];

    private static readonly Dictionary<string, Format> ByExtension = All
        .SelectMany(format => format.Extensions.Select(extension => (extension, format)))
        .ToDictionary(pair => pair.extension, pair => pair.format, StringComparer.OrdinalIgnoreCase);

    /// <param name="extension">With or without the dot.</param>
    public static Format? Find(string extension) => ByExtension.GetValueOrDefault(extension.TrimStart('.'));

    /// <summary>What a file can become, the most likely first. A file can also become its own format again, to make it smaller; that is last, but for videos it is what most people want.</summary>
    public static IReadOnlyList<Format> TargetsOf(Source source)
    {
        var from = source.Format;
        Format[] texts = source.HasTexts ? [Srt] : [];
        Format[] targets = from.Kind switch
        {
            Kind.Picture when source.IsAnimated => [Mp4, Gif, WebP, WebM, Png, Jpg],
            Kind.Picture => PicturesFor(from),
            Kind.Video => [Mp4, Mp3, Gif, WebM, Mov, Mkv, M4a, Wav, Flac, Ogg, Opus, Jpg, Png, .. texts],
            Kind.Sound => from == Mp3 ? [Wav, M4a, Flac, Ogg, Opus, Aiff, Mp3] : [Mp3, Wav, M4a, Flac, Ogg, Opus, Aiff],
            Kind.Subtitles => from == Srt ? [Vtt, Ass] : [Srt, Vtt, Ass],
            Kind.Table => from == Csv ? [Xlsx, Json, Tsv] : from == Tsv ? [Csv, Xlsx, Json] : [Csv, Json, Tsv, Xlsx],
            Kind.Data => from == Json ? source.IsList ? [Csv, Xlsx, Yaml, Tsv] : [Yaml, Toml] : from == Yaml ? [Json, Toml] : [Json, Yaml],
            _ => from == Pdf ? [Jpg, Png, Text, Pdf]
                : Documents.NeedsOffice(from) ? [Pdf]
                : from == Text ? []
                : from == Markdown ? [Html, Pdf, Docx, Epub, Odt, Rtf, Text]
                : from == Docx ? [Pdf, Markdown, Html, Odt, Epub, Rtf, Text]
                : [Pdf, Docx, Markdown, Html, Epub, Odt, Rtf, Text],
        };
        if (from == Xlsx && Documents.HasOffice || from == Xls && Documents.HasOffice)
            targets = [.. targets, Pdf];
        // Only what gains something from being made again stays its own target.
        bool again = from.Writes && (from.Kind is Kind.Video or Kind.Sound or Kind.Picture || from == Pdf) && from != Wav && from != Aiff && from != Flac && from != Bmp && from != Ico;
        // Who drops an MP4 wants it smaller more often than only its sound.
        return from == Mp4 ? targets : [.. targets.Where(target => target != from), .. again ? [from] : Array.Empty<Format>()];
    }

    private static Format[] PicturesFor(Format from)
    {
        Format[] all = [Jpg, Png, WebP, Avif, Jxl, Pdf, Gif, Tiff, Bmp, Ico];
        // What has sharp edges or see-through parts becomes a PNG. Everything else is most likely a photo for someone who can't open it.
        return from == Jpg || from == Svg || from == Ico || from == Gif ? [Png, .. all.Where(format => format != Png)] : all;
    }
}
