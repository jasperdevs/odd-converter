using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ImageMagick;

namespace OddConverter.Engine;

/// <summary>Turns the pages of a PDF into pictures or text, with PDFium, which is what Chrome shows PDFs with.</summary>
internal static partial class PdfReader
{
    /// <summary>PDFium does one thing at a time.</summary>
    private static readonly object Gate = new();
    private static bool _ready;

    public static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        if (target == Formats.Pdf)
            return ToPdf(source, options, progress, stop);
        var bytes = File.ReadAllBytes(source.Path);
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        nint document = 0;
        try
        {
            int count;
            lock (Gate)
            {
                Begin();
                document = FPDF_LoadMemDocument64(pin.AddrOfPinnedObject(), (nuint)bytes.Length, 0);
                if (document == 0)
                    throw new ConversionException(FPDF_GetLastError() == 4 ? HasPassword : Problems.Damaged);
                count = FPDF_GetPageCount(document);
            }

            if (count == 0)
                throw new ConversionException(Problems.Damaged);
            int[] pages = Pages(options.Pages, count);
            return target == Formats.Text ? ToText(document, pages, source, options, progress, stop) : ToPictures(document, pages, source, target, options, progress, stop);
        }
        finally
        {
            if (document != 0)
                lock (Gate)
                    FPDF_CloseDocument(document);
            pin.Free();
        }
    }

    private static (string[], Message?) ToText(nint document, int[] pages, Source source, Options options, Action<double> progress, CancellationToken stop)
    {
        var text = new StringBuilder();
        for (int i = 0; i < pages.Length; i++)
        {
            stop.ThrowIfCancellationRequested();
            lock (Gate)
            {
                nint page = FPDF_LoadPage(document, pages[i]), words = page == 0 ? 0 : FPDFText_LoadPage(page);
                if (words != 0)
                {
                    int length = FPDFText_CountChars(words);
                    if (length > 0)
                    {
                        var buffer = new ushort[length + 1];
                        int written = FPDFText_GetText(words, 0, length, buffer);
                        if (written > 1)
                            text.Append(MemoryMarshal.Cast<ushort, char>(buffer.AsSpan(0, written - 1)));
                    }

                    FPDFText_ClosePage(words);
                }

                if (page != 0)
                    FPDF_ClosePage(page);
            }

            text.Append("\n\n");
            progress((i + 1.0) / pages.Length);
        }

        // PDFium marks a hyphen at the end of a line with this.
        string result = text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\uFFFE", "-", StringComparison.Ordinal).Trim();
        if (result.Length == 0)
            throw new ConversionException("There is no text in this PDF, only pictures.");
        return ([Images.Save(new UTF8Encoding(false).GetBytes(result + "\n"), source, Formats.Text, options, stop)], null);
    }

    private static (string[], Message?) ToPictures(nint document, int[] pages, Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        string name = options.NameFor(source), folder = Conversion.FolderOf(source, options);
        if (pages.Length == 1)
        {
            using var picture = Draw(document, pages[0], options);
            return ([Images.Save(Images.Encode(picture, target, options, stop), source, target, options, stop)], null);
        }

        using var all = new SafeFile(folder, "");
        string number = new('0', (pages.Max() + 1).ToString(CultureInfo.InvariantCulture).Length);
        for (int i = 0; i < pages.Length; i++)
        {
            stop.ThrowIfCancellationRequested();
            using var picture = Draw(document, pages[i], options);
            File.WriteAllBytes(Path.Combine(all.Path, $"{name}-{(pages[i] + 1).ToString(number, CultureInfo.InvariantCulture)}{target.Extension}"), Images.Encode(picture, target, options, stop));
            progress((i + 1.0) / pages.Length);
        }

        string kept = all.Keep(source, options, "", stop);
        return ([.. Directory.GetFiles(kept).Order(StringComparer.Ordinal)], new("{0} pages, in a folder.", pages.Length));
    }

    /// <summary>One page of a file, for looking at it.</summary>
    /// <param name="index">From 0. The last one, if it has not so many.</param>
    internal static MagickImage DrawOne(Source source, int index, Options options)
    {
        using var file = new Opened(source.Path);
        return Draw(file.Document, Math.Clamp(index, 0, file.Count - 1), options);
    }

    /// <summary>How many pages it has.</summary>
    public static int Count(Source source)
    {
        using var file = new Opened(source.Path);
        return file.Count;
    }

    private static MagickImage Draw(nint document, int index, Options options)
    {
        byte[] pixels;
        int width, height;
        lock (Gate)
        {
            nint page = FPDF_LoadPage(document, index);
            if (page == 0)
                throw new ConversionException(Problems.Damaged);
            try
            {
                double wide = FPDF_GetPageWidthF(page), high = FPDF_GetPageHeightF(page);
                double scale = options.MaxPixels is { } side ? side / Math.Max(wide, high) : options.Pick(110, 200, 300) / 72.0 * (options.Share ?? 1);
                scale = Math.Min(scale, 12_000 / Math.Max(wide, high)); // posters
                (width, height) = (Math.Max(1, (int)Math.Round(wide * scale)), Math.Max(1, (int)Math.Round(high * scale)));
                pixels = new byte[width * 4 * height];
                Array.Fill(pixels, (byte)255);
                var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                try
                {
                    nint bitmap = FPDFBitmap_CreateEx(width, height, 3, pin.AddrOfPinnedObject(), width * 4);
                    FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, 0x01); // with comments and filled forms
                    FPDFBitmap_Destroy(bitmap);
                }
                finally
                {
                    pin.Free();
                }
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }

        var picture = new MagickImage();
        picture.ReadPixels(pixels, new PixelReadSettings((uint)width, (uint)height, StorageType.Char, "BGRP"));
        picture.Alpha(AlphaAction.Off);
        picture.ColorSpace = ColorSpace.sRGB;
        Images.Change(picture, options.Edit);
        return picture;
    }

    [DllImport("pdfium")] private static extern void FPDF_InitLibrary();
    [DllImport("pdfium")] private static extern nint FPDF_LoadMemDocument64(nint data, nuint size, nint password);
    [DllImport("pdfium")] private static extern uint FPDF_GetLastError();
    [DllImport("pdfium")] private static extern int FPDF_GetPageCount(nint document);
    [DllImport("pdfium")] private static extern void FPDF_CloseDocument(nint document);
    [DllImport("pdfium")] private static extern nint FPDF_LoadPage(nint document, int index);
    [DllImport("pdfium")] private static extern void FPDF_ClosePage(nint page);
    [DllImport("pdfium")] private static extern float FPDF_GetPageWidthF(nint page);
    [DllImport("pdfium")] private static extern float FPDF_GetPageHeightF(nint page);
    [DllImport("pdfium")] private static extern nint FPDFBitmap_CreateEx(int width, int height, int format, nint pixels, int stride);
    [DllImport("pdfium")] private static extern void FPDFBitmap_Destroy(nint bitmap);
    [DllImport("pdfium")] private static extern void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);
    [DllImport("pdfium")] private static extern nint FPDFText_LoadPage(nint page);
    [DllImport("pdfium")] private static extern void FPDFText_ClosePage(nint text);
    [DllImport("pdfium")] private static extern int FPDFText_CountChars(nint text);
    [DllImport("pdfium")] private static extern int FPDFText_GetText(nint text, int start, int count, [Out] ushort[] result);
}
