using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ImageMagick;

namespace OddConverter.Engine;

/// <summary>Turns the pages of a PDF into pictures or text, with PDFium, which is what Chrome shows PDFs with.</summary>
internal static class PdfReader
{
    /// <summary>PDFium does one thing at a time.</summary>
    private static readonly object Gate = new();
    private static bool _ready;

    public static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        var bytes = File.ReadAllBytes(source.Path);
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        nint document = 0;
        try
        {
            int count;
            lock (Gate)
            {
                if (!_ready)
                    FPDF_InitLibrary();
                _ready = true;
                document = FPDF_LoadMemDocument64(pin.AddrOfPinnedObject(), (nuint)bytes.Length, 0);
                if (document == 0)
                    throw new ConversionException(FPDF_GetLastError() == 4 ? "This PDF has a password." : Problems.Damaged);
                count = FPDF_GetPageCount(document);
            }

            if (count == 0)
                throw new ConversionException(Problems.Damaged);
            return target == Formats.Text ? ToText(document, count, source, options, progress, stop) : ToPictures(document, count, source, target, options, progress, stop);
        }
        finally
        {
            if (document != 0)
                lock (Gate)
                    FPDF_CloseDocument(document);
            pin.Free();
        }
    }

    private static (string[], Message?) ToText(nint document, int count, Source source, Options options, Action<double> progress, CancellationToken stop)
    {
        var text = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            stop.ThrowIfCancellationRequested();
            lock (Gate)
            {
                nint page = FPDF_LoadPage(document, i), words = page == 0 ? 0 : FPDFText_LoadPage(page);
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
            progress((i + 1.0) / count);
        }

        // PDFium marks a hyphen at the end of a line with this.
        string result = text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\uFFFE", "-", StringComparison.Ordinal).Trim();
        if (result.Length == 0)
            throw new ConversionException("There is no text in this PDF, only pictures.");
        return ([Images.Save(new UTF8Encoding(false).GetBytes(result + "\n"), Conversion.FolderOf(source, options), Path.GetFileNameWithoutExtension(source.Path), Formats.Text, options.KeepDates ? source : null)], null);
    }

    private static (string[], Message?) ToPictures(nint document, int count, Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        string name = Path.GetFileNameWithoutExtension(source.Path), folder = Conversion.FolderOf(source, options);
        if (count == 1)
        {
            using var picture = Draw(document, 0, options);
            return ([Images.Save(Images.Encode(picture, target, options, stop), folder, name, target, options.KeepDates ? source : null)], null);
        }

        using var all = new SafeFile(folder, "");
        string number = new('0', count.ToString(CultureInfo.InvariantCulture).Length);
        for (int i = 0; i < count; i++)
        {
            stop.ThrowIfCancellationRequested();
            using var picture = Draw(document, i, options);
            File.WriteAllBytes(Path.Combine(all.Path, $"{name}-{(i + 1).ToString(number, CultureInfo.InvariantCulture)}{target.Extension}"), Images.Encode(picture, target, options, stop));
            progress((i + 1.0) / count);
        }

        string kept = all.Keep(name, "", options.KeepDates ? source : null);
        return ([.. Directory.GetFiles(kept).Order(StringComparer.Ordinal)], new("{0} pages, in a folder.", count));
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
                double scale = options.MaxPixels is { } side ? side / Math.Max(wide, high) : options.Pick(110, 200, 300) / 72.0;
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
