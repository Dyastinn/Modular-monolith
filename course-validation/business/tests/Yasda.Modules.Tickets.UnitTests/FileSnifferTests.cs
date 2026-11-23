using System.IO.Compression;
using System.Text;
using AwesomeAssertions;
using Yasda.Modules.Tickets.Domain;

namespace Yasda.Modules.Tickets.UnitTests;

// What a file really is, decided from its bytes. Each test builds the smallest file that starts the way the real format does.
public class FileSnifferTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0];
    private static readonly byte[] OldOffice = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0];

    // A ZIP file in memory holding empty entries with these names.
    private static byte[] Zip(params string[] entryNames)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in entryNames)
                zip.CreateEntry(name);
        }
        return stream.ToArray();
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void A_png_is_an_image()
    {
        var file = FileSniffer.Identify(Png, "screenshot.png");

        file.Should().Be(new SniffedFile(FileKind.Image, "image/png"));
    }

    [Fact]
    public void A_jpeg_may_be_called_jpg_or_jpeg()
    {
        FileSniffer.Identify(Jpeg, "photo.jpg")!.Value.Kind.Should().Be(FileKind.Image);
        FileSniffer.Identify(Jpeg, "photo.JPEG")!.Value.Kind.Should().Be(FileKind.Image);
    }

    [Fact]
    public void A_gif_and_a_webp_are_images()
    {
        FileSniffer.Identify("GIF89a\0\0"u8.ToArray(), "a.gif")!.Value.Kind.Should().Be(FileKind.Image);

        var webp = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();
        FileSniffer.Identify(webp, "a.webp")!.Value.ContentType.Should().Be("image/webp");
    }

    [Fact]
    public void A_pdf_is_a_pdf()
    {
        var file = FileSniffer.Identify("%PDF-1.7\n"u8.ToArray(), "invoice.pdf");

        file.Should().Be(new SniffedFile(FileKind.Pdf, "application/pdf"));
    }

    [Fact]
    public void A_word_file_is_a_zip_with_content_types_and_a_word_folder()
    {
        var file = FileSniffer.Identify(Zip("[Content_Types].xml", "word/document.xml"), "report.docx");

        file!.Value.Kind.Should().Be(FileKind.Office);
        file.Value.ContentType.Should().Contain("wordprocessingml");
    }

    [Fact]
    public void An_excel_file_and_a_powerpoint_file_are_told_apart_by_their_folders()
    {
        FileSniffer.Identify(Zip("[Content_Types].xml", "xl/workbook.xml"), "sheet.xlsx")!.Value.ContentType.Should().Contain("spreadsheetml");
        FileSniffer.Identify(Zip("[Content_Types].xml", "ppt/presentation.xml"), "deck.pptx")!.Value.ContentType.Should().Contain("presentationml");
    }

    [Fact]
    public void An_ordinary_zip_is_an_archive_and_is_refused()
    {
        FileSniffer.Identify(Zip("notes.txt", "photo.png"), "stuff.zip").Should().BeNull();
        FileSniffer.Identify(Zip("notes.txt"), "report.docx").Should().BeNull();
    }

    [Fact]
    public void Bytes_that_only_start_like_a_zip_are_refused_without_a_crash()
    {
        FileSniffer.Identify([0x50, 0x4B, 0x03, 0x04, 1, 2, 3], "report.docx").Should().BeNull();
    }

    [Fact]
    public void The_old_office_formats_are_told_by_their_names()
    {
        FileSniffer.Identify(OldOffice, "letter.doc")!.Value.ContentType.Should().Be("application/msword");
        FileSniffer.Identify(OldOffice, "budget.xls")!.Value.ContentType.Should().Be("application/vnd.ms-excel");
        FileSniffer.Identify(OldOffice, "setup.msi").Should().BeNull();
    }

    [Fact]
    public void Text_and_logs_are_accepted_as_text()
    {
        FileSniffer.Identify(Text("Could not connect: Peña"), "error.log")!.Value.Kind.Should().Be(FileKind.Text);
        FileSniffer.Identify(Text("a,b\n1,2"), "table.csv")!.Value.ContentType.Should().Be("text/csv; charset=utf-8");
    }

    [Theory]
    [InlineData("run.sh")]
    [InlineData("setup.ps1")]
    [InlineData("page.html")]
    [InlineData("app.js")]
    [InlineData("noextension")]
    public void A_script_is_text_too_but_its_name_is_not_accepted(string name)
    {
        FileSniffer.Identify(Text("echo hello"), name).Should().BeNull();
    }

    [Fact]
    public void A_file_that_is_not_what_its_name_says_is_refused()
    {
        var program = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 };   // a Windows program starts with "MZ"

        FileSniffer.Identify(program, "picture.png").Should().BeNull();
        FileSniffer.Identify(Png, "picture.pdf").Should().BeNull();
        FileSniffer.Identify(Png, "picture.exe").Should().BeNull();
    }

    [Fact]
    public void Binary_data_with_a_zero_byte_is_not_text()
    {
        FileSniffer.Identify([0x61, 0x00, 0x62], "data.txt").Should().BeNull();
    }

    [Fact]
    public void Bytes_that_are_not_valid_utf8_are_not_text()
    {
        FileSniffer.Identify([0x61, 0xFF, 0xFE, 0x62], "data.txt").Should().BeNull();
    }
}
