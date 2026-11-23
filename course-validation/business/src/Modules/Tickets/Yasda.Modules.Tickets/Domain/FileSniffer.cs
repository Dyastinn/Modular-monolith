using System.IO.Compression;
using System.Text;

namespace Yasda.Modules.Tickets.Domain;

// Decides what a file really is from its first bytes, never from what the sender says it is. The file's name then has to fit the
// kind: a script saved as notes.txt is only text, but notes.sh is refused even though it is valid text too.
internal static class FileSniffer
{
    private const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string Pptx = "application/vnd.openxmlformats-officedocument.presentationml.presentation";

    private static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegStart = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] GifStart = "GIF8"u8.ToArray();
    private static readonly byte[] PdfStart = "%PDF-"u8.ToArray();
    private static readonly byte[] ZipStart = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] OleStart = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    // null: not a kind of file a ticket accepts, or a name that doesn't fit what the file is.
    public static SniffedFile? Identify(byte[] bytes, string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        if (StartsWith(bytes, PngStart)) return Named(FileKind.Image, "image/png", extension, ".png");
        if (StartsWith(bytes, JpegStart)) return Named(FileKind.Image, "image/jpeg", extension, ".jpg", ".jpeg");
        if (StartsWith(bytes, GifStart)) return Named(FileKind.Image, "image/gif", extension, ".gif");
        if (IsWebP(bytes)) return Named(FileKind.Image, "image/webp", extension, ".webp");
        if (StartsWith(bytes, PdfStart)) return Named(FileKind.Pdf, "application/pdf", extension, ".pdf");
        if (StartsWith(bytes, ZipStart)) return OfficeOpenXml(bytes, extension);
        if (StartsWith(bytes, OleStart)) return OldOffice(extension);
        if (IsPlainText(bytes)) return PlainText(extension);
        return null;
    }

    private static SniffedFile? Named(FileKind kind, string contentType, string extension, params string[] extensions)
    {
        if (!extensions.Contains(extension)) return null;
        return new SniffedFile(kind, contentType);
    }

    // A Word, Excel or PowerPoint file is a ZIP with a [Content_Types].xml inside. Any other ZIP is an archive, and archives are refused.
    private static SniffedFile? OfficeOpenXml(byte[] bytes, string extension)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var hasContentTypes = zip.Entries.Any(e => e.FullName == "[Content_Types].xml");
            if (!hasContentTypes) return null;

            if (zip.Entries.Any(e => e.FullName.StartsWith("word/", StringComparison.Ordinal))) return Named(FileKind.Office, Docx, extension, ".docx");
            if (zip.Entries.Any(e => e.FullName.StartsWith("xl/", StringComparison.Ordinal))) return Named(FileKind.Office, Xlsx, extension, ".xlsx");
            if (zip.Entries.Any(e => e.FullName.StartsWith("ppt/", StringComparison.Ordinal))) return Named(FileKind.Office, Pptx, extension, ".pptx");
            return null;
        }
        catch (InvalidDataException)
        {
            return null;   // starts like a ZIP but isn't one
        }
    }

    // The old .doc, .xls and .ppt formats. The kind of document is told by the name, because the bytes only say "old Office file".
    private static SniffedFile? OldOffice(string extension)
    {
        if (extension == ".doc") return new SniffedFile(FileKind.Office, "application/msword");
        if (extension == ".xls") return new SniffedFile(FileKind.Office, "application/vnd.ms-excel");
        if (extension == ".ppt") return new SniffedFile(FileKind.Office, "application/vnd.ms-powerpoint");
        return null;
    }

    private static SniffedFile? PlainText(string extension)
    {
        if (extension == ".csv") return new SniffedFile(FileKind.Text, "text/csv; charset=utf-8");
        return Named(FileKind.Text, "text/plain; charset=utf-8", extension, ".txt", ".log");
    }

    // Text has no signature, so it is text when every byte is valid UTF-8 and none is a zero byte (which only binary files have).
    private static bool IsPlainText(byte[] bytes)
    {
        if (bytes.Contains((byte)0)) return false;
        try
        {
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    // A WebP file is RIFF, four bytes of size, then "WEBP".
    private static bool IsWebP(byte[] bytes)
    {
        if (bytes.Length < 12) return false;
        var riff = bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8);
        var webp = bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8);
        return riff && webp;
    }

    private static bool StartsWith(byte[] bytes, byte[] start)
    {
        return bytes.AsSpan().StartsWith(start);
    }
}
