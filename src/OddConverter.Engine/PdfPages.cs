using System.Globalization;
using System.Runtime.InteropServices;

namespace OddConverter.Engine;

/// <summary>Takes pages out of PDFs, turns them, and puts PDFs behind each other. The pages themselves stay as they are.</summary>
internal static partial class PdfReader
{
    /// <summary>A PDF that is open. Everything else about it has to happen inside <see cref="Gate"/>.</summary>
    private sealed class Opened : IDisposable
    {
        private readonly GCHandle _pin;
        public nint Document { get; }
        public int Count { get; }

        public Opened(string path)
        {
            var bytes = Images.ReadFile(path);
            _pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            lock (Gate)
            {
                Begin();
                Document = FPDF_LoadMemDocument64(_pin.AddrOfPinnedObject(), (nuint)bytes.Length, 0);
                uint error = Document == 0 ? FPDF_GetLastError() : 0;
                Count = Document == 0 ? 0 : FPDF_GetPageCount(Document);
                if (Count > 0)
                    return;
                _pin.Free();
                throw new ConversionException(error == 4 ? HasPassword : Problems.Damaged);
            }
        }

        public void Dispose()
        {
            lock (Gate)
                FPDF_CloseDocument(Document);
            _pin.Free();
        }
    }

    public static readonly Message HasPassword = "This PDF has a password.";

    private static void Begin()
    {
        if (!_ready)
            FPDF_InitLibrary();
        _ready = true;
    }

    /// <exception cref="ConversionException">It can't be read, or has not these pages.</exception>
    public static void Check(string path, string? pages)
    {
        using var pdf = new Opened(path);
        Pages(pages, pdf.Count);
    }

    /// <summary>One PDF of all of these, each with the pages and the turn that were chosen for it.</summary>
    /// <returns>With which page each begins, and how many there are.</returns>
    public static (int[] First, int Pages) Put(IReadOnlyList<(string Path, string? Pages, int Turn)> parts, string to, Action<double> progress, CancellationToken stop)
    {
        nint result;
        lock (Gate)
        {
            Begin();
            result = FPDF_CreateNewDocument();
        }

        try
        {
            var first = new int[parts.Count];
            int at = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                stop.ThrowIfCancellationRequested();
                using var from = new Opened(parts[i].Path);
                int[] pages = Pages(parts[i].Pages, from.Count);
                first[i] = at + 1;
                lock (Gate)
                {
                    if (!FPDF_ImportPagesByIndex(result, from.Document, pages, (uint)pages.Length, at))
                        throw new ConversionException(Problems.Damaged);
                    if (i == 0)
                        FPDF_CopyViewerPreferences(result, from.Document);
                    for (int page = at; parts[i].Turn != 0 && page < at + pages.Length; page++)
                    {
                        nint one = FPDF_LoadPage(result, page);
                        if (one == 0)
                            continue;
                        FPDFPage_SetRotation(one, (FPDFPage_GetRotation(one) + parts[i].Turn / 90) % 4);
                        FPDF_ClosePage(one);
                    }
                }

                at += pages.Length;
                progress(0.9 * (i + 1) / parts.Count);
            }

            using var file = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            Exception? problem = null;
            WriteBlock write = (_, data, size) =>
            {
                try
                {
                    unsafe { file.Write(new ReadOnlySpan<byte>((void*)data, (int)size)); }
                    return 1;
                }
                catch (IOException ex)
                {
                    problem = ex;
                    return 0;
                }
            };
            var writer = new Writer { Version = 1, Write = Marshal.GetFunctionPointerForDelegate(write) };
            bool saved;
            lock (Gate)
                saved = FPDF_SaveAsCopy(result, ref writer, 0);
            GC.KeepAlive(write);
            if (!saved)
                throw problem ?? new ConversionException(Problems.Damaged);
            return (first, at);
        }
        finally
        {
            lock (Gate)
                FPDF_CloseDocument(result);
        }
    }

    /// <summary>One PDF with some pages, or turned, or smaller.</summary>
    private static (string[], Message?) ToPdf(Source source, Options options, Action<double> progress, CancellationToken stop)
    {
        using var file = new SafeFile(Conversion.FolderOf(source, options), ".pdf");
        Message? note = null;
        bool isSmaller = options.Quality == Quality.Small || options.ExactQuality is not null || options.MaxBytes is not null;
        if (options.Pages is null && options.Edit.Turn == 0)
            File.WriteAllBytes(file.Path, Images.ReadFile(source.Path));
        else
            Put([(source.Path, options.Pages, options.Edit.Turn)], file.Path, done => progress(isSmaller ? done * 0.3 : done), stop);
        if (isSmaller)
            note = Shrink(file.Path, options, progress, stop);
        if (options.Pages is null && options.Edit.Turn == 0 && new FileInfo(file.Path).Length > source.Size * 0.98)
            throw NothingToDoException.NotSmaller(source, options);
        return ([file.Keep(source, options, ".pdf", stop)], note);
    }

    /// <summary>The pictures in it lose what nobody sees. When it has to fit into a size, they lose more until it does.</summary>
    /// <returns>That it can be seen, if it can.</returns>
    internal static Message? Shrink(string path, Options options, Action<double> progress, CancellationToken stop)
    {
        var bytes = File.ReadAllBytes(path);
        (int Dots, int Quality)[] steps = options.MaxBytes is null ? options.ExactQuality is { } exact ? [(exact < 50 ? 96 : 150, exact)] : [(150, 62), (110, 50)] : [(200, 78), (150, 68), (120, 58), (96, 48), (72, 38), (50, 30)];
        for (int i = 0; i < steps.Length; i++)
        {
            if (bytes.Length <= options.MaxBytes)
                return null;
            double from = 0.3 + 0.65 * i / steps.Length, share = 0.65 / steps.Length;
            byte[] file = Make(steps[i].Dots, steps[i].Quality, new Watching(done => progress(from + share * done)));
            if (options.MaxBytes is { } most ? file.Length > most : file.Length > bytes.Length * 0.8 && i < steps.Length - 1)
                continue;
            // As much as fits, instead of a lot less.
            if (options.MaxBytes is not null && i > 0 && Make((steps[i].Dots + steps[i - 1].Dots) / 2, (steps[i].Quality + steps[i - 1].Quality) / 2, null) is var better && better.Length <= options.MaxBytes && better.Length > file.Length)
                file = better;
            if (file.Length < bytes.Length)
                File.WriteAllBytes(path, file);
            return options.MaxBytes is not null && steps[i].Dots < 150 ? new("Its pictures are less sharp, so that it fits.") : null;
        }

        throw new ConversionException(Problems.TooSmall);

        byte[] Make(int dots, int quality, IProgress<Odd.Core.Progress>? report)
        {
            var ask = new Odd.Core.Ask().Bytes(bytes).Number(dots).Number(quality);
            return Odd.Core.Engine.RunAsync("shrink", ask, (ref Odd.Core.Answer answer) =>
            {
                _ = (answer.Number(), answer.Number());
                return answer.Bytes().ToArray();
            }, progress: report, cancel: stop).GetAwaiter().GetResult();
        }
    }

    private sealed class Watching(Action<double> report) : IProgress<Odd.Core.Progress>
    {
        public void Report(Odd.Core.Progress value) => report(value.Total == 0 ? 0 : (double)value.Done / value.Total);
    }

    /// <summary>Which pages "1-3, 7, 9-" means, from 0. Also backwards, as in "5-1".</summary>
    internal static int[] Pages(string? wanted, int count)
    {
        if (string.IsNullOrWhiteSpace(wanted))
            return [.. Enumerable.Range(0, count)];
        var pages = new List<int>();
        foreach (var (from, to) in Ranges(wanted) ?? throw new ConversionException(new("These pages don't work: {0}. Write them like 1-3, 7.", wanted)))
        {
            int first = from ?? 1, last = to ?? count;
            if (first > count || from is not null && to is not null && last > count)
                throw new ConversionException(new("It has only {0} pages.", count));
            for (int page = first; ; page += first <= last ? 1 : -1)
            {
                pages.Add(page - 1);
                if (page == last)
                    break;
            }
        }

        return [.. pages];
    }

    /// <returns>Null when it makes no sense.</returns>
    internal static List<(int? From, int? To)>? Ranges(string text)
    {
        var ranges = new List<(int?, int?)>();
        foreach (var part in text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ends = part.Replace('–', '-').Split('-');
            int? Number(string end) => int.TryParse(end, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is > 0 and < 1_000_000 ? number : null;
            if (ends.Length > 2 || ends.Length == 2 && ends[0].Length == 0 && ends[1].Length == 0 || Array.Exists(ends, end => end.Length > 0 && Number(end) is null))
                return null;
            ranges.Add(ends.Length == 1 ? (Number(ends[0]), Number(ends[0])) : (Number(ends[0]), Number(ends[1])));
        }

        return ranges.Count == 0 ? null : ranges;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WriteBlock(nint self, nint data, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Writer
    {
        public int Version;
        public nint Write;
    }

    [DllImport("pdfium")] private static extern nint FPDF_CreateNewDocument();
    [DllImport("pdfium")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDF_ImportPagesByIndex(nint to, nint from, int[] pages, uint count, int at);
    [DllImport("pdfium")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDF_CopyViewerPreferences(nint to, nint from);
    [DllImport("pdfium")] private static extern int FPDFPage_GetRotation(nint page);
    [DllImport("pdfium")] private static extern void FPDFPage_SetRotation(nint page, int turn);
    [DllImport("pdfium")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDF_SaveAsCopy(nint document, ref Writer writer, uint flags);
}
