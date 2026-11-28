# Lesson 28 — Attachments: Files on Tickets, Stored and Served Safely

Good day, developer! Until now a ticket is words. But "the printer shows an error" is much easier to fix with a screenshot of the error, and "the report won't open" with the report itself. Today people can attach files to a ticket. And the moment you let strangers upload files to a server, you have taken on a risk, so most of today is about saying no: no programs, no scripts, no file bigger than the limit, no file whose bytes lie about its name. It takes about three hours. Are you ready? Let's begin!

## What we'll build

| Piece | What it is |
|---|---|
| **`FileSniffer`** | Decides what a file really is from its first bytes, then checks that its name fits |
| **`TicketAttachment`** | A file on a ticket: the row in the database, with a generated name for the file itself |
| **`AttachmentSettings`** | One row an Admin edits: the size limit (1 to 25 MB) and four switches for the kinds of file |
| **A file store** | Keeps the files in a folder outside the database and outside the web root |
| **A virus scanner** | Off by default. When `ClamAv:Host` is set, every upload is scanned first |
| **Four endpoints** | Upload, download, remove, and read or change the limits |
| **Two screens** | A "Files" section on the ticket page, and an Admin page called "Attachments" |

## Why we build it this way

### The pain: trusting what the sender says

The easy upload is a form with a file input. The server gets a name (`holiday.png`), a content type the browser guessed (`image/png`) and some bytes, and saves them under that name. Every one of those three can be a lie.

- **The name.** Someone sends `../../app/appsettings.json` and the "save under that name" line overwrites your configuration. This is called **path traversal**.
- **The content type.** It is only what the sender says. A Windows program called `holiday.png` still arrives with `image/png`.
- **The bytes.** A file that is really HTML or JavaScript, served back to another person's browser, can run in their session as your site.

So we trust none of them. Let's fix each one.

### The fix: decide from the bytes, store under our own name, send it back as a download

- **The kind of file is decided from its first bytes.** Most formats begin with a fixed signature: a PNG begins `89 50 4E 47`, a PDF begins `%PDF-`. The name must then fit the kind. A program called `holiday.png` begins `MZ`, matches nothing we accept, and is refused.
- **The file is stored under a name we generate.** A `Guid`, in a folder the web server never serves. The person's name for it is only text in the database. It never becomes a path.
- **Every download says `Content-Disposition: attachment`.** The browser saves the file instead of opening it as a page, so even a file that slipped through cannot run as part of our site.
- **The upload is the raw body of the request, not a form.** Let's talk about why, because it is the least obvious decision today.

### Why not a form?

A form with a file in it (`multipart/form-data`) makes ASP.NET Core demand an **antiforgery token**, a secret a page must send back to prove the request came from our own page. We have not needed one so far, because our JSON endpoints are safe in a quieter way: a web page on another site can post a *form* to us, but it cannot send `application/json`, because the browser would first ask our API for permission (a **CORS preflight**) and our API gives none.

A raw file is the same. We take the file as `application/octet-stream` in the body, with the name in the address. A page on another site cannot send that content type either, and we answer any other content type with `415 Unsupported Media Type`. The upload is exactly as safe as the JSON endpoints, and we need no antiforgery machinery.

### Now, let's be honest about the cost here

- **The whole file is read into memory** before it is checked, because the sniffer and the scanner need the bytes. With a limit of 25 MB at most, that is acceptable. A limit of gigabytes would need streaming to disk first.
- **Sniffing is a filter, not a guarantee.** A real PNG can carry something nasty in a corner. That is what the optional virus scanner and `attachment` downloads are for. No single layer is the defence.
- **A file and its row are two writes** in two places, and no transaction covers both. We order them so a crash leaves a harmless leftover file, never a row pointing at nothing.
- **The old Word and Excel formats** (`.doc`, `.xls`, `.ppt`) say only "old Office file" in their bytes. For those, the name decides which one it is.

## 1. The kinds of file, and the sniffer

Four kinds. An Admin can switch each one off, so they are a type of their own:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/FileKind.cs (new)
namespace Yasda.Modules.Tickets.Domain;

// The four kinds of file a ticket accepts. An Admin switches each kind on or off.
internal enum FileKind
{
    Image,
    Pdf,
    Office,
    Text
}

// What FileSniffer found out about a file: its kind, and the content type to send when it is downloaded.
internal readonly record struct SniffedFile(FileKind Kind, string ContentType);
```

Now the sniffer. It is a pure function from bytes and a name to "what is this, or nothing". Because it is pure, we can test it with no web server and no disk.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/FileSniffer.cs (new)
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
```

A few lines you could not have guessed:

- **`"GIF8"u8`** is a **UTF-8 string literal**. It is the bytes of the text, as a `ReadOnlySpan<byte>`, and `.ToArray()` makes the array we compare against. It is a short way to write `[0x47, 0x49, 0x46, 0x38]`.
- **`.docx`, `.xlsx` and `.pptx` are ZIP files.** Inside, a Word file has a `word/` folder, Excel an `xl/` folder, PowerPoint a `ppt/` folder. That is how we tell them apart, and why an ordinary ZIP (no `[Content_Types].xml`) is refused: archives can hide anything.
- **A file is text** when every byte is valid UTF-8 and none is zero. That also describes a shell script, which is why the *name* then has to be `.txt`, `.log` or `.csv`. A script called `run.sh` is valid text and is still refused.
- **Every refusal is `null`.** The sniffer never throws for a bad file. A `null` means "not accepted", and the handler turns it into one error.

## 2. The ticket's side

An attachment is a child of the ticket, like a message. That is what keeps the rules in one place: only the ticket decides whether a file may be added or removed.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketAttachment.cs (new)
namespace Yasda.Modules.Tickets.Domain;

// A file on a ticket. The file itself is kept outside the database under StoredName, a generated name that tells nothing about
// the file, so a name sent by a person is never used as a path.
internal sealed class TicketAttachment
{
    public const int FileNameMaxLength = 150;

    private TicketAttachment() { }

    internal TicketAttachment(Guid storedName, UserId authorId, string authorName, string fileName, string contentType, long sizeBytes,
        bool isInternal, DateTime createdUtc)
    {
        StoredName = storedName;
        AuthorId = authorId;
        AuthorName = authorName;
        FileName = fileName;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        IsInternal = isInternal;
        CreatedUtc = createdUtc;
    }

    public long Id { get; private set; }
    public Guid StoredName { get; private set; }
    public UserId AuthorId { get; private set; }
    public string AuthorName { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long SizeBytes { get; private set; }
    public bool IsInternal { get; private set; }
    public DateTime CreatedUtc { get; private set; }

    // A browser sends the bare name, but other clients may send a whole path. Only the last part is kept, without control characters.
    public static string CleanName(string fileName)
    {
        var lastSlash = fileName.LastIndexOfAny(['/', '\\']);
        var name = fileName[(lastSlash + 1)..];
        var visible = name.Where(c => !char.IsControl(c)).ToArray();
        return new string(visible).Trim();
    }
}
```

`CleanName` is the second line of defence against path traversal. The first is that the name is never a path at all. This one keeps what is *shown* to people tidy: `../../secret name.png` becomes `secret name.png`.

Now the ticket. Four new errors first, then the new methods. Open `TicketsErrors.cs` and add:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/TicketsErrors.cs (added)
    public static readonly ErrorCode AttachmentEmpty = new("TICKETS-0019", "The file is empty",
        "Choose a file that has something in it.");
    public static readonly ErrorCode AttachmentTooLarge = new("TICKETS-0020", "The file is too large",
        "Choose a smaller file. The limit is on the Attachments screen (an Admin can change it).");
    public static readonly ErrorCode AttachmentTypeNotAllowed = new("TICKETS-0021", "That kind of file isn't accepted",
        "Images (PNG, JPEG, GIF, WebP), PDF, Word, Excel and PowerPoint files, and text files (.txt, .log, .csv) can be attached, unless an Admin has switched a kind off. The file's content has to match its name.");
    public static readonly ErrorCode TooManyAttachments = new("TICKETS-0022", "This ticket has too many files",
        "A ticket holds up to 20 files. Remove one that is no longer needed, or put several files into one document.");
    public static readonly ErrorCode RequesterCannotAttachInternally = new("TICKETS-0023", "Only staff can add an internal file",
        "Add the file as a normal attachment instead. Internal files are for agents to share among themselves.");
    public static readonly ErrorCode CannotRemoveAttachment = new("TICKETS-0024", "You can't remove that file",
        "Only the person who added a file, a team lead or an admin can remove it.");
    public static readonly ErrorCode VirusFound = new("TICKETS-0025", "The file was refused by the virus scanner",
        "The scanner found something harmful in the file. Don't open it; scan the computer it came from.");
    public static readonly ErrorCode ScannerUnavailable = new("TICKETS-0026", "Files can't be checked right now",
        "The virus scanner didn't answer, so no file is accepted until it does. Try again in a few minutes, or tell an admin.");
```

Each code has its own page in the error catalog from lesson 07, so people who see "TICKETS-0021" get the explanation above.

In `Ticket.cs`, add a limit, the list, and the two methods. The list follows the same pattern as `_messages`: a private field the outside sees as read-only.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added, next to MessageMaxLength and _messages)
    public const int MaxAttachments = 20;

    private readonly List<TicketAttachment> _attachments = [];
    public IReadOnlyList<TicketAttachment> Attachments => _attachments;
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ticket.cs (added, after Reply)
    // The file has already been checked (size, kind, virus scan) by the time it gets here; the ticket decides whether this person may
    // add it now. Like a reply, it touches the ticket so two changes at once are noticed.
    public TicketAttachment AddAttachment(Guid storedName, UserId author, string authorName, string fileName, string contentType, long sizeBytes,
        bool isInternal, bool authorIsStaff, DateTime nowUtc)
    {
        EnsureNotFinished();
        if (isInternal && !authorIsStaff)
            throw new DomainException(TicketsErrors.RequesterCannotAttachInternally);
        if (_attachments.Count >= MaxAttachments)
            throw new DomainException(TicketsErrors.TooManyAttachments);

        var attachment = new TicketAttachment(storedName, author, authorName, fileName, contentType, sizeBytes, isInternal, nowUtc);
        _attachments.Add(attachment);
        UpdatedUtc = nowUtc;
        return attachment;
    }

    // The name the file was stored under, so the caller can delete it, or null when this person can't see such a file here.
    public Guid? RemoveAttachment(long attachmentId, UserId by, bool byIsStaff, bool byIsLead, DateTime nowUtc)
    {
        EnsureNotFinished();
        var attachment = _attachments.SingleOrDefault(a => a.Id == attachmentId);
        if (attachment is null) return null;
        if (attachment.IsInternal && !byIsStaff) return null;
        if (attachment.AuthorId != by && !byIsLead)
            throw new DomainException(TicketsErrors.CannotRemoveAttachment);

        _attachments.Remove(attachment);
        UpdatedUtc = nowUtc;
        return attachment.StoredName;
    }
```

Look at the order in `RemoveAttachment`. A requester who asks to remove an *internal* file gets `null`, "no such file", not "you may not". That is on purpose: saying "you may not" would confirm the file exists. Hiding means hiding completely. The rule is the same one lesson 09 used for other people's tickets: a 404, never a 403.

`UpdatedUtc = nowUtc` matters too. Tickets carry a concurrency token (lesson 11), and touching the ticket makes two people changing it at once collide instead of overwriting each other.

## 3. The settings

One row for the whole installation, in the same shape as lesson 26's automatic rules.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/AttachmentSettings.cs (new)
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Domain;

// How big an attachment may be and which kinds of file are accepted. One row for the whole installation, edited by an Admin.
internal sealed class AttachmentSettings : AggregateRoot<AttachmentSettingsId>
{
    public const int SmallestLimitMb = 1;
    public const int LargestLimitMb = 25;
    public const int DefaultLimitMb = 10;

    private AttachmentSettings() { }

    public int MaxSizeMb { get; private set; }
    public bool AllowImages { get; private set; }
    public bool AllowPdf { get; private set; }
    public bool AllowOffice { get; private set; }
    public bool AllowText { get; private set; }

    public DateTime UpdatedUtc { get; private set; }
    public UserId UpdatedById { get; private set; }
    public string UpdatedByName { get; private set; } = "";

    public long MaxBytes => MaxSizeMb * 1024L * 1024L;

    // The real row is seeded by the migration; Create is how the domain makes one (and how the tests do).
    public static AttachmentSettings Create(UserId by, string byName, DateTime nowUtc)
    {
        return new AttachmentSettings
        {
            Id = new AttachmentSettingsId(1),
            MaxSizeMb = DefaultLimitMb,
            AllowImages = true,
            AllowPdf = true,
            AllowOffice = true,
            AllowText = true,
            UpdatedUtc = nowUtc,
            UpdatedById = by,
            UpdatedByName = byName,
        };
    }

    // The range of the limit is checked where the request comes in.
    public void Change(int maxSizeMb, bool allowImages, bool allowPdf, bool allowOffice, bool allowText, UserId by, string byName, DateTime nowUtc)
    {
        MaxSizeMb = maxSizeMb;
        AllowImages = allowImages;
        AllowPdf = allowPdf;
        AllowOffice = allowOffice;
        AllowText = allowText;
        UpdatedUtc = nowUtc;
        UpdatedById = by;
        UpdatedByName = byName;
    }

    public bool Allows(FileKind kind)
    {
        return kind switch
        {
            FileKind.Image => AllowImages,
            FileKind.Pdf => AllowPdf,
            FileKind.Office => AllowOffice,
            _ => AllowText,
        };
    }
}
```

`kind switch { ... }` is a **switch expression**: it picks one value by matching. It reads like a table, which is why it is the one place in this lesson we use it. The `_` is "anything else", here `Text`.

It needs its id type next to the others in `Ids.cs`:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Domain/Ids.cs (added)
internal readonly record struct AttachmentSettingsId(int Value);
```

## 4. Where the files live, and the scanner

The store is a small interface with one real implementation. The interface exists so the handlers don't know about folders, and so a later change (a network disk) touches one class.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/AttachmentStore.cs (new)
namespace Yasda.Modules.Tickets.Infrastructure;

// Where the files themselves live: outside the database and outside the web root, so nothing can fetch one by its address.
internal interface IAttachmentStore
{
    Task SaveAsync(Guid name, byte[] content, CancellationToken ct);
    Stream OpenRead(Guid name);
    void Delete(Guid name);
}

// One file per attachment in one folder, named by the attachment's generated id. A person's file name never becomes a path.
internal sealed class FileAttachmentStore(string directory) : IAttachmentStore
{
    public async Task SaveAsync(Guid name, byte[] content, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(PathOf(name), content, ct);
    }

    public Stream OpenRead(Guid name)
    {
        return File.OpenRead(PathOf(name));
    }

    // A file that is already gone is not a problem: the aim is that it isn't there.
    public void Delete(Guid name)
    {
        File.Delete(PathOf(name));
    }

    private string PathOf(Guid name)
    {
        return Path.Combine(directory, name.ToString("N"));
    }
}
```

`Path.Combine(directory, name.ToString("N"))` is the whole safety story in one line. `name` is a `Guid`, and a `Guid` written with `"N"` is 32 hex digits. There is nothing in it a person typed, so there is nothing to traverse.

The virus scanner follows the same shape: an interface, a "do nothing" default, and a real one.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/VirusScanner.cs (new)
using System.Net.Sockets;
using System.Text;

namespace Yasda.Modules.Tickets.Infrastructure;

internal enum ScanResult
{
    Clean,
    Infected,
    Unavailable
}

internal interface IVirusScanner
{
    Task<ScanResult> ScanAsync(byte[] content, CancellationToken ct);
}

// The default: no scanner is set up, so nothing is scanned. ClamAv:Host switches the real one on.
internal sealed class NoVirusScanner : IVirusScanner
{
    public Task<ScanResult> ScanAsync(byte[] content, CancellationToken ct)
    {
        return Task.FromResult(ScanResult.Clean);
    }
}

// Talks to a ClamAV daemon (clamd) over TCP with its INSTREAM command: the file goes over in chunks, each led by its length as four
// bytes, and a chunk of length zero ends it. The daemon answers "stream: OK" or "stream: <name> FOUND".
internal sealed class ClamAvScanner(string host, int port) : IVirusScanner
{
    private const int ChunkSize = 8192;
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(30);

    public async Task<ScanResult> ScanAsync(byte[] content, CancellationToken ct)
    {
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(ct);
        giveUp.CancelAfter(GiveUpAfter);

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, giveUp.Token);
            var stream = client.GetStream();

            await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), giveUp.Token);
            for (var start = 0; start < content.Length; start += ChunkSize)
            {
                var length = Math.Min(ChunkSize, content.Length - start);
                await stream.WriteAsync(BigEndian(length), giveUp.Token);
                await stream.WriteAsync(content.AsMemory(start, length), giveUp.Token);
            }
            await stream.WriteAsync(BigEndian(0), giveUp.Token);

            var answer = await ReadAnswerAsync(stream, giveUp.Token);
            if (answer.EndsWith("OK", StringComparison.Ordinal)) return ScanResult.Clean;
            if (answer.EndsWith("FOUND", StringComparison.Ordinal)) return ScanResult.Infected;
            return ScanResult.Unavailable;   // an ERROR answer, such as "size limit exceeded"
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException)
        {
            if (ct.IsCancellationRequested) throw;   // the caller gave up, not the scanner
            return ScanResult.Unavailable;
        }
    }

    private static byte[] BigEndian(int number)
    {
        return [(byte)(number >> 24), (byte)(number >> 16), (byte)(number >> 8), (byte)number];
    }

    // The answer ends with a zero byte (because the command began with 'z').
    private static async Task<string> ReadAnswerAsync(NetworkStream stream, CancellationToken ct)
    {
        var answer = new List<byte>();
        var one = new byte[1];
        while (await stream.ReadAsync(one, ct) == 1)
        {
            if (one[0] == 0) break;
            answer.Add(one[0]);
        }
        return Encoding.UTF8.GetString(answer.ToArray()).Trim();
    }
}
```

**ClamAV** is a free, open-source virus scanner. Its daemon, `clamd`, listens on a port and scans what it is sent. We write the client ourselves, because the conversation is tiny: send `zINSTREAM`, then chunks each led by four bytes of length, then a zero-length chunk; read one line back. About forty lines, and nothing to license. ClamAV itself is GPL-licensed, so we run it as a separate container and talk to it over the network. Our MIT code is never linked with it.

Two decisions in `ScanAsync` deserve a sentence each:

- **Unreachable means no.** If the scanner is configured but does not answer, the answer is `Unavailable`, and the upload is refused. Letting files through "because the scanner is down" would turn the scanner off exactly when someone wants it off.
- **Thirty seconds, then give up.** A scanner that hangs must not hang the upload forever. The linked token cancels after `GiveUpAfter`. And the `catch` separates "the scanner gave up" (unavailable) from "the caller gave up" (rethrow): if the *request* was cancelled, that is not the scanner's fault.

This is the first time you meet a **`TcpClient`**. It is a plain network connection: connect to a host and a port, get a stream, read and write bytes. HTTP is just one conversation people have over it.

## 5. Store them and read them

First, three registrations in `TicketsDbContext`. An attachment is mapped as a table owned by the ticket (the same `OwnsMany` as the messages), and the settings get their own table with a seeded row:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added, inside the Ticket's mapping, after the messages)
            e.OwnsMany(x => x.Attachments, a =>
            {
                a.ToTable("ticket_attachment");
                a.WithOwner().HasForeignKey("TicketId");
                a.HasKey(x => x.Id);
                a.Property(x => x.Id).UseIdentityColumn();
                a.Property(x => x.AuthorName).HasMaxLength(100);
                a.Property(x => x.FileName).HasMaxLength(TicketAttachment.FileNameMaxLength);
                a.Property(x => x.ContentType).HasMaxLength(100);
                a.HasIndex(x => x.StoredName).IsUnique();
            });
            e.Navigation(x => x.Attachments).HasField("_attachments").UsePropertyAccessMode(PropertyAccessMode.Field);
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added, a new entity next to the automation settings)
        builder.Entity<AttachmentSettings>(e =>
        {
            e.ToTable("attachment_settings", t =>
            {
                t.HasCheckConstraint("ck_attachment_settings_size", "max_size_mb BETWEEN 1 AND 25");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.UpdatedByName).HasMaxLength(100);
            e.Property<uint>("RowVersion").IsRowVersion().HasColumnName("xmin");
            e.Ignore(x => x.MaxBytes);
            e.Ignore(x => x.DomainEvents);
            // Every installation starts with 10 MB and every kind of file allowed.
            e.HasData(new
            {
                Id = new AttachmentSettingsId(1),
                MaxSizeMb = Domain.AttachmentSettings.DefaultLimitMb,
                AllowImages = true,
                AllowPdf = true,
                AllowOffice = true,
                AllowText = true,
                UpdatedUtc = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc),
                UpdatedById = new UserId(0),
                UpdatedByName = "Installation default",
            });
        });
```

The check constraint is the database saying no on its own: even if a bug in our code let `0` or `5000` through, PostgreSQL would refuse the row. The same rule is checked in the validator in step 6, so a person gets a polite error, and the constraint is the net under it.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added, with the other DbSets)
    public DbSet<AttachmentSettings> AttachmentSettings => Set<AttachmentSettings>();
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (added, in ConfigureConventions, and a converter at the bottom of the file)
        configuration.Properties<AttachmentSettingsId>().HaveConversion<AttachmentSettingsIdConverter>();
```

```csharp
internal sealed class AttachmentSettingsIdConverter() : ValueConverter<AttachmentSettingsId, int>(v => v.Value, v => new AttachmentSettingsId(v));
```

Before we create the migration, one tidy-up. `OnModelCreating` has grown by about a hundred lines since lesson 05, and this lesson just added two more mappings. A method of two hundred lines is hard to scan, so let's split it: one private method per entity, and `OnModelCreating` becomes a list of calls.

Move each `builder.Entity<...>(e => { ... })` block, unchanged, into its own `private static void` method that takes the `ModelBuilder`, and call them in order:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/TicketsDbContext.cs (after: OnModelCreating is only calls)
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.HasSequence<long>("ticket_id_seq");
        ConfigureOutboxMessage(b);
        ConfigureAutomationSettings(b);
        ConfigureAttachmentSettings(b);
        ConfigureTicketSla(b);
        ConfigureCategory(b);
        ConfigureTicket(b);
    }

    private static void ConfigureAttachmentSettings(ModelBuilder b)
    {
        b.Entity<AttachmentSettings>(e =>
        {
            // ... the block you just added, unchanged ...
        });
    }
```

The parameter is called `b` in the reference build, and you may have called it `builder`; either is fine, as long as the body inside the lambda stays the same. Nothing about the model changes, so EF Core will see no difference, and the next migration is empty of surprises. You can prove that: `dotnet ef migrations has-pending-model-changes` before you split and after should say the same thing.

Now the migration:

```bash
dotnet ef migrations add AddAttachments --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

Open the generated file. It should create two tables, `ticket_attachment` (with a foreign key to `ticket`, and a unique index on `stored_name`) and `attachment_settings`, and insert the one seeded row. You do not edit it. Our reference build, which squashes each module into one `InitialCreate`, ends up with the same two tables; your migration history is only longer.

Reading is two SQL functions and a second migration, as always. The first returns a ticket's files; the second returns one file for a download, or no row when this person may not have it:

```sql
-- src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Sql/Functions/tickets.get_ticket_attachments.v1.sql
-- A ticket's files, oldest first. Internal files only when the caller is staff.
CREATE OR REPLACE FUNCTION tickets.get_ticket_attachments(p_id bigint, p_include_internal boolean)
RETURNS TABLE (id bigint, author_id bigint, author_name text, file_name text, content_type text, size_bytes bigint,
               is_internal boolean, created_utc timestamptz)
LANGUAGE sql STABLE
AS $$
    SELECT a.id, a.author_id, a.author_name::text, a.file_name::text, a.content_type::text, a.size_bytes,
           a.is_internal, a.created_utc
    FROM tickets.ticket_attachment a
    WHERE a.ticket_id = p_id AND (p_include_internal OR NOT a.is_internal)
    ORDER BY a.created_utc, a.id;
$$;

-- One file to download, or no row when it doesn't exist or the caller may not see it: someone else's ticket (p_requester_id) or an
-- internal file (p_include_internal false).
CREATE OR REPLACE FUNCTION tickets.get_attachment(p_ticket_id bigint, p_id bigint, p_requester_id bigint, p_include_internal boolean)
RETURNS TABLE (stored_name uuid, file_name text, content_type text)
LANGUAGE sql STABLE
AS $$
    SELECT a.stored_name, a.file_name::text, a.content_type::text
    FROM tickets.ticket_attachment a
    JOIN tickets.ticket t ON t.id = a.ticket_id
    WHERE a.ticket_id = p_ticket_id AND a.id = p_id
      AND (p_requester_id IS NULL OR t.requester_id = p_requester_id)
      AND (p_include_internal OR NOT a.is_internal);
$$;
```

```sql
-- src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Sql/Functions/tickets.get_attachment_settings.v1.sql
-- The attachment limits and who changed them last. There is one row.
CREATE OR REPLACE FUNCTION tickets.get_attachment_settings()
RETURNS TABLE (max_size_mb integer, allow_images boolean, allow_pdf boolean, allow_office boolean, allow_text boolean,
               updated_utc timestamptz, updated_by_id bigint, updated_by_name text)
LANGUAGE sql STABLE
AS $$
    SELECT s.max_size_mb, s.allow_images, s.allow_pdf, s.allow_office, s.allow_text,
           s.updated_utc, s.updated_by_id, s.updated_by_name::text
    FROM tickets.attachment_settings s
    ORDER BY s.id
    LIMIT 1;
$$;
```

Look at the `WHERE` of `get_attachment`. The privacy rule is *in the query*: "this requester's ticket" and "not internal unless staff" are conditions of the lookup, so a file the person may not see is not a forbidden row, it is no row. The handler cannot forget to check, because there is nothing to check.

```bash
dotnet ef migrations add AddAttachmentFunctions --project src/Modules/Tickets/Yasda.Modules.Tickets --output-dir Infrastructure/Migrations
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Infrastructure/Migrations/<timestamp>_AddAttachmentFunctions.cs (the file EF Core made; replace its content)
using Microsoft.EntityFrameworkCore.Migrations;
using Yasda.Shared.BuildingBlocks;

#nullable disable

namespace Yasda.Modules.Tickets.Infrastructure.Migrations
{
    // The read-side SQL functions ship with the tables they read.
    public partial class AddAttachmentFunctions : Migration
    {
        private static string Sql(string file)
        {
            return EmbeddedSql.Read(typeof(AddAttachmentFunctions).Assembly, file);
        }

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql("tickets.get_ticket_attachments.v1.sql"));
            migrationBuilder.Sql(Sql("tickets.get_attachment_settings.v1.sql"));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_ticket_attachments(bigint, boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_attachment(bigint, bigint, bigint, boolean);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS tickets.get_attachment_settings();");
        }
    }
}
```

The first `Up` line runs the file that holds *both* attachment functions, so one `Sql(...)` call creates `get_ticket_attachments` and `get_attachment`.

## 6. The endpoints

### Upload

The handler is the longest piece today, because it is where every defence meets. Read it as a list of questions, in order. Each one is cheaper than the next, so a bad file fails as early as possible.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/UploadAttachment/UploadAttachmentHandler.cs (new)
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

// The file's name and whether it is internal come in the address; the file itself is the body of the request.
internal sealed record UploadAttachmentQuery(string FileName, bool IsInternal = false);

internal sealed class UploadAttachmentQueryValidator : AbstractValidator<UploadAttachmentQuery>
{
    public UploadAttachmentQueryValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(TicketAttachment.FileNameMaxLength);
    }
}

internal sealed record UploadAttachmentCommand(long TicketId, string FileName, bool IsInternal, Stream Content);

internal sealed class UploadAttachmentHandler(TicketsDbContext db, ICurrentUser currentUser, IUserDirectory users, IAttachmentStore store,
    IVirusScanner scanner, TimeProvider time)
{
    // The new attachment's id, or null when there is no such ticket for this person.
    public async Task<long?> HandleAsync(UploadAttachmentCommand cmd, CancellationToken ct)
    {
        var me = new UserId(currentUser.UserId);
        var isStaff = TicketRoles.IsHandler(currentUser.Role);
        var ticket = await db.GetVisibleTicketAsync(cmd.TicketId, me, isStaff, ct);
        if (ticket is null) return null;

        var settings = await db.AttachmentSettings.SingleAsync(ct);
        var content = await ReadAsync(cmd.Content, settings.MaxBytes, ct);
        if (content.Length == 0) throw new DomainException(TicketsErrors.AttachmentEmpty);

        var fileName = TicketAttachment.CleanName(cmd.FileName);
        var sniffed = FileSniffer.Identify(content, fileName);
        if (sniffed is null || !settings.Allows(sniffed.Value.Kind))
            throw new DomainException(TicketsErrors.AttachmentTypeNotAllowed);

        var scan = await scanner.ScanAsync(content, ct);
        if (scan == ScanResult.Infected) throw new DomainException(TicketsErrors.VirusFound);
        if (scan == ScanResult.Unavailable) throw new DomainException(TicketsErrors.ScannerUnavailable);

        var myName = await users.NameOfAsync(currentUser.UserId, ct) ?? currentUser.Username;
        var storedName = Guid.NewGuid();
        var attachment = ticket.AddAttachment(storedName, me, myName, fileName, sniffed.Value.ContentType, content.Length,
            cmd.IsInternal, isStaff, time.GetUtcNow().UtcDateTime);

        // The file first, then the row: a crash in between leaves a file nobody points to, never a row pointing at no file.
        await store.SaveAsync(storedName, content, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            store.Delete(storedName);
            throw;
        }
        return attachment.Id;
    }

    // Reads the request's body, and stops as soon as it is bigger than the limit instead of reading all of it.
    private static async Task<byte[]> ReadAsync(Stream body, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await body.ReadAsync(chunk, ct);
            if (read == 0) break;

            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes) throw new DomainException(TicketsErrors.AttachmentTooLarge);
        }
        return buffer.ToArray();
    }
}
```

The questions, in order:

1. **Is there such a ticket for this person?** `GetVisibleTicketAsync` (lesson 10) loads it only if the person may see it. Otherwise `null`, and the endpoint answers 404.
2. **Is the file small enough?** `ReadAsync` stops reading the moment the body passes the limit. A person who sends a 5 GB body costs us 10 MB of reading, not 5 GB.
3. **Is it empty?** An empty file is not an attachment.
4. **What is it?** The sniffer, then the Admin's switches.
5. **Is it clean?** The scanner.
6. **May this person add it here?** `ticket.AddAttachment` (internal files, the limit of twenty, a finished ticket).
7. **Save the file, then the row.** And if the row fails, delete the file.

A word on that last one, because the ordering is the whole point. There are two places to write, a disk and a database, and no transaction spans both. Whichever goes first, a crash between the two leaves something behind. If the row went first, a crash would leave a row whose file does not exist: a broken download, forever. If the file goes first, a crash leaves a file no row points to: wasted disk, and no one ever sees it. The second is the harmless one, so the file goes first.

The endpoint takes the stream from the request and enforces the content type:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/UploadAttachment/UploadAttachmentEndpoint.cs (new)
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal static class UploadAttachmentEndpoint
{
    // The body is the file itself, sent as application/octet-stream, not a multipart form. A form would make ASP.NET Core demand an
    // antiforgery token, and a web page on another site can post a form to us but cannot send this content type (the browser would
    // first ask the API's permission, and the API gives none). Every other content type is refused, so that stays true.
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/tickets/{id:long}/attachments",
            async Task<Results<Created<CreatedId>, NotFound, StatusCodeHttpResult>> (long id, [AsParameters] UploadAttachmentQuery query,
                HttpRequest request, UploadAttachmentHandler handler, CancellationToken ct) =>
            {
                if (request.ContentType != "application/octet-stream")
                    return TypedResults.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var attachmentId = await handler.HandleAsync(new UploadAttachmentCommand(id, query.FileName, query.IsInternal, request.Body), ct);
                if (attachmentId is null) return TypedResults.NotFound();
                return TypedResults.Created($"/api/tickets/{id}/attachments/{attachmentId}", new CreatedId(attachmentId.Value));
            })
            .RequireAuthorization();
    }
}
```

`[AsParameters]` (lesson 08) turns `?fileName=...&isInternal=...` into the `UploadAttachmentQuery` record, and the validation filter from lesson 03 runs its validator before this lambda does. `request.Body` is the raw stream; we never touch a form.

### Download

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/DownloadAttachment/DownloadAttachmentHandler.cs (new)
using Dapper;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal sealed record DownloadAttachmentQuery(long TicketId, long AttachmentId);

internal sealed record AttachmentRow(Guid StoredName, string FileName, string ContentType);

internal sealed record AttachmentFile(Stream Content, string FileName, string ContentType);

internal sealed class DownloadAttachmentHandler(IDbConnectionFactory connections, ICurrentUser currentUser, IAttachmentStore store)
{
    // null when there is no such file for this person: someone else's ticket, an internal file, or no file at all.
    public async Task<AttachmentFile?> HandleAsync(DownloadAttachmentQuery q, CancellationToken ct)
    {
        var isStaff = TicketRoles.IsHandler(currentUser.Role);
        long? requesterId = null;
        if (!isStaff) requesterId = currentUser.UserId;

        await using var conn = connections.Create();
        var row = await conn.QuerySingleOrDefaultAsync<AttachmentRow>(new CommandDefinition(
            "SELECT * FROM tickets.get_attachment(@TicketId, @AttachmentId, @RequesterId, @IsStaff)",
            new { q.TicketId, q.AttachmentId, RequesterId = requesterId, IsStaff = isStaff }, cancellationToken: ct));
        if (row is null) return null;

        // The row exists but the file is gone (someone cleaned the folder): treated like no file, not a crash.
        try
        {
            return new AttachmentFile(store.OpenRead(row.StoredName), row.FileName, row.ContentType);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/DownloadAttachment/DownloadAttachmentEndpoint.cs (new)
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Tickets.Features;

internal static class DownloadAttachmentEndpoint
{
    // Always a download, never shown in the page: fileDownloadName makes the answer "Content-Disposition: attachment; filename*=...".
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/tickets/{ticketId:long}/attachments/{attachmentId:long}",
            async Task<Results<FileStreamHttpResult, NotFound>> (long ticketId, long attachmentId, DownloadAttachmentHandler handler, CancellationToken ct) =>
            {
                var file = await handler.HandleAsync(new DownloadAttachmentQuery(ticketId, attachmentId), ct);
                if (file is null) return TypedResults.NotFound();
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .RequireAuthorization();
    }
}
```

The third argument of `TypedResults.File` is the whole safety feature: giving a download name makes ASP.NET Core send `Content-Disposition: attachment; filename*=UTF-8''screenshot.png`. The browser saves the file instead of displaying it. The `filename*=` form also carries names with spaces and accents correctly.

One thing is still missing, and we say so rather than pretend. A second header, `X-Content-Type-Options: nosniff`, tells the browser "believe the `Content-Type` I sent, don't guess a different one". We do not have that header yet. Lesson 32 adds it, together with the other security headers, to every answer the API sends, and then adds a line to today's download test. Until then, `attachment` is the protection that matters: a file that is never displayed never needs to be sniffed.

### Remove

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/RemoveAttachment/RemoveAttachmentHandler.cs (new)
using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal sealed record RemoveAttachmentCommand(long TicketId, long AttachmentId);

internal sealed class RemoveAttachmentHandler(TicketsDbContext db, ICurrentUser currentUser, IAttachmentStore store, TimeProvider time)
{
    // false when there is no such file for this person.
    public async Task<bool> HandleAsync(RemoveAttachmentCommand cmd, CancellationToken ct)
    {
        var me = new UserId(currentUser.UserId);
        var isStaff = TicketRoles.IsHandler(currentUser.Role);
        var ticket = await db.GetVisibleTicketAsync(cmd.TicketId, me, isStaff, ct);
        if (ticket is null) return false;

        var isLead = TicketRoles.Leads.Contains(currentUser.Role);
        var storedName = ticket.RemoveAttachment(cmd.AttachmentId, me, isStaff, isLead, time.GetUtcNow().UtcDateTime);
        if (storedName is null) return false;

        // The row goes first: if deleting the file fails, what is left is a file nobody points to, which does no harm.
        await db.SaveChangesAsync(ct);
        store.Delete(storedName.Value);
        return true;
    }
}
```

Here the order is the other way round, and for the same reason. Removing the row first means a crash leaves a file nobody points to. Removing the file first would leave a row pointing at nothing. The harmless leftover is always a file.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/RemoveAttachment/RemoveAttachmentEndpoint.cs (new)
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Yasda.Modules.Tickets.Features;

internal static class RemoveAttachmentEndpoint
{
    // Whether this person may remove this file is the ticket's call (the one who added it, a team lead or an admin).
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapDelete("/tickets/{ticketId:long}/attachments/{attachmentId:long}",
            async Task<Results<NoContent, NotFound>> (long ticketId, long attachmentId, RemoveAttachmentHandler handler, CancellationToken ct) =>
            {
                var found = await handler.HandleAsync(new RemoveAttachmentCommand(ticketId, attachmentId), ct);
                if (!found) return TypedResults.NotFound();
                return TypedResults.NoContent();
            })
            .RequireAuthorization();
    }
}
```

### The limits

Read and change the limits, in one file, in the same shape as lesson 26's. Anyone signed in may read them (the upload form tells people what is accepted). Only an Admin may change them.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/AttachmentSettings/AttachmentSettingsFeatures.cs (new)
using Dapper;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Yasda.Modules.Identity.Contracts;
using Yasda.Modules.Tickets.Domain;
using Yasda.Modules.Tickets.Infrastructure;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Modules.Tickets.Features;

internal sealed record AttachmentSettingsDto(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText,
    DateTime UpdatedUtc, long UpdatedById, string UpdatedByName);

internal sealed class GetAttachmentSettingsHandler(IDbConnectionFactory connections)
{
    public async Task<AttachmentSettingsDto> HandleAsync(CancellationToken ct)
    {
        await using var conn = connections.Create();
        return await conn.QuerySingleAsync<AttachmentSettingsDto>(new CommandDefinition("SELECT * FROM tickets.get_attachment_settings()", cancellationToken: ct));
    }
}

internal sealed record ChangeAttachmentSettingsCommand(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText);

internal sealed class ChangeAttachmentSettingsHandler(TicketsDbContext db, ICurrentUser currentUser, IUserDirectory users, TimeProvider time)
{
    public async Task HandleAsync(ChangeAttachmentSettingsCommand cmd, CancellationToken ct)
    {
        var settings = await db.AttachmentSettings.SingleAsync(ct);

        var myName = await users.NameOfAsync(currentUser.UserId, ct) ?? currentUser.Username;
        settings.Change(cmd.MaxSizeMb, cmd.AllowImages, cmd.AllowPdf, cmd.AllowOffice, cmd.AllowText,
            new UserId(currentUser.UserId), myName, time.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
    }
}

internal sealed record ChangeAttachmentSettingsRequest(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText);

internal sealed class ChangeAttachmentSettingsRequestValidator : AbstractValidator<ChangeAttachmentSettingsRequest>
{
    public ChangeAttachmentSettingsRequestValidator()
    {
        RuleFor(x => x.MaxSizeMb).InclusiveBetween(AttachmentSettings.SmallestLimitMb, AttachmentSettings.LargestLimitMb);
    }
}

internal static class AttachmentSettingsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        // Anyone signed in may read the limits: the upload form tells people what is accepted.
        app.MapGet("/attachment-settings", async Task<Ok<AttachmentSettingsDto>> (GetAttachmentSettingsHandler handler, CancellationToken ct) =>
        {
            return TypedResults.Ok(await handler.HandleAsync(ct));
        })
        .RequireAuthorization();

        app.MapPut("/attachment-settings", async Task<NoContent> (ChangeAttachmentSettingsRequest body, ChangeAttachmentSettingsHandler handler, CancellationToken ct) =>
        {
            await handler.HandleAsync(new ChangeAttachmentSettingsCommand(body.MaxSizeMb, body.AllowImages, body.AllowPdf, body.AllowOffice, body.AllowText), ct);
            return TypedResults.NoContent();
        })
        .RequireAuthorization(policy => policy.RequireRole(Roles.Admin));
    }
}
```

### The ticket carries its files

`GET /api/tickets/{id}` now returns the files too. In `GetTicketHandler.cs`, add the row type, one more `SELECT` in the multi-query, one more read, and the new list in the result:

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/GetTicket/GetTicketHandler.cs (changed)
// Before: TicketSlaDto? Sla, IReadOnlyList<TicketMessageDto> Messages);
// After:
internal sealed record TicketDetailDto(long Id, string Subject, string Status, string Priority, long RequesterId, string RequesterName,
    long? AssigneeId, string? AssigneeName, DateTime CreatedUtc, DateTime UpdatedUtc, DateTime? FirstResponseUtc,
    DateTime? ResolvedUtc, DateTime? ClosedUtc, string? CancelReason, long? CategoryId, string? CategoryName, long? TeamId, string? TeamName,
    TicketSlaDto? Sla, IReadOnlyList<TicketMessageDto> Messages, IReadOnlyList<TicketAttachmentDto> Attachments);

internal sealed record TicketAttachmentDto(long Id, long AuthorId, string AuthorName, string FileName, string ContentType, long SizeBytes,
    bool IsInternal, DateTime CreatedUtc);
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/GetTicket/GetTicketHandler.cs (changed, inside HandleAsync)
            """
            SELECT * FROM tickets.get_ticket(@TicketId, @RequesterId);
            SELECT * FROM tickets.get_ticket_messages(@TicketId, @IsStaff);
            SELECT * FROM tickets.get_ticket_attachments(@TicketId, @IsStaff);
            """, new { q.TicketId, RequesterId = requesterId, IsStaff = isStaff }, cancellationToken: ct));

        var row = await multi.ReadSingleOrDefaultAsync<TicketRow>();
        if (row is null) return null;
        var messages = (await multi.ReadAsync<TicketMessageDto>()).ToList();
        var attachments = (await multi.ReadAsync<TicketAttachmentDto>()).ToList();
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/Features/GetTicket/GetTicketHandler.cs (changed, the return at the end)
        return new TicketDetailDto(row.Id, row.Subject, row.Status, row.Priority, row.RequesterId, row.RequesterName,
            row.AssigneeId, row.AssigneeName, row.CreatedUtc, row.UpdatedUtc, row.FirstResponseUtc, row.ResolvedUtc,
            row.ClosedUtc, row.CancelReason, row.CategoryId, row.CategoryName, row.TeamId, row.TeamName, sla, messages, attachments);
```

The same `@IsStaff` that hides internal notes hides internal files, from the same query. Nothing else in the handler changes.

### Register it

In `TicketsModule.cs`: the store and scanner (singletons, because they hold no per-request state), the handlers, and the endpoints.

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added, in AddTicketsModule)
        // The files live in a folder outside the web root (a volume in the Compose file). A virus scanner is used only when one is set up.
        services.AddSingleton<IAttachmentStore>(sp =>
            new FileAttachmentStore(Path.GetFullPath(sp.GetRequiredService<IConfiguration>()["Attachments:Directory"] ?? "attachments")));
        services.AddSingleton<IVirusScanner>(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var host = config["ClamAv:Host"];
            if (string.IsNullOrWhiteSpace(host)) return new NoVirusScanner();
            return new ClamAvScanner(host, config.GetValue("ClamAv:Port", 3310));
        });

        services.AddScoped<UploadAttachmentHandler>();
        services.AddScoped<DownloadAttachmentHandler>();
        services.AddScoped<RemoveAttachmentHandler>();
        services.AddScoped<GetAttachmentSettingsHandler>();
        services.AddScoped<ChangeAttachmentSettingsHandler>();
```

```csharp
// src/Modules/Tickets/Yasda.Modules.Tickets/TicketsModule.cs (added, in MapTicketsEndpoints, next to the other Map calls)
        UploadAttachmentEndpoint.Map(tickets);
        DownloadAttachmentEndpoint.Map(tickets);
        RemoveAttachmentEndpoint.Map(tickets);
        AttachmentSettingsEndpoints.Map(tickets);
```

And two lines of configuration:

```json
// src/Yasda.Api/appsettings.json (added)
  "Attachments": {
    "Directory": "attachments"
  },
  "ClamAv": {
    "Host": "",
    "Port": 3310
  },
```

`Attachments:Directory` is a relative folder, so running from the project folder creates `attachments/` there. In production, lesson 33 points it at a volume. An empty `ClamAv:Host` means "no scanner", which is what `NoVirusScanner` is for. The folder must never be inside `wwwroot`, or the static-file middleware would serve every file by its address.

You also need `/attachments/` in `.gitignore`, so no uploaded file is ever committed.

## 7. The screens

First, the browser app's models. Add the two records, and a list on `TicketDetail`:

```csharp
// src/Yasda.Web/Models/Models.cs (added)
public sealed record TicketAttachment(long Id, long AuthorId, string AuthorName, string FileName, string ContentType, long SizeBytes,
    bool IsInternal, DateTime CreatedUtc);

public sealed record AttachmentSettings(int MaxSizeMb, bool AllowImages, bool AllowPdf, bool AllowOffice, bool AllowText, DateTime UpdatedUtc, string UpdatedByName);
```

```csharp
// src/Yasda.Web/Models/Models.cs (changed: TicketDetail gets one more list at the end)
// Before: TicketSlaFacts? Sla, List<TicketMessage> Messages)
// After:  TicketSlaFacts? Sla, List<TicketMessage> Messages, List<TicketAttachment> Attachments)
```

`ApiClient` learns to upload. Unlike its other calls, the body is a stream with the one content type the API accepts:

```csharp
// src/Yasda.Web/Services/ApiClient.cs (added; and add "using System.Net.Http.Headers;" at the top)
    // Sends a file as the request's body. It goes as application/octet-stream, not a form: the API accepts nothing else.
    public async Task<bool> Upload(string url, Stream file, string? success = null)
    {
        using var content = new StreamContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        var response = await Change(() => http.PostAsync(url, content));
        if (!response.IsSuccessStatusCode) return await Fail<bool>(response);
        if (success is not null) notices.Success(success);
        return true;
    }
```

And `Format` learns to write a size the way people read it:

```csharp
// src/Yasda.Web/Shared/Format.cs (added)
    // A file's size the way people read it: 800 B, 12.5 KB, 3 MB.
    public static string Size(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{(bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} KB";
        return $"{(bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture)} MB";
    }
```

### The "Files" section

A component the ticket page drops in. It lists the files, lets a person remove one (after asking inline, like every destructive action in this app), and lets them choose a file to attach:

```razor
@* src/Yasda.Web/Shared/TicketAttachments.razor (new) *@
@inject ApiClient Api
@inject Notices Notices

<section aria-labelledby="files">
    <h2 id="files">Files</h2>
    @if (Attachments.Count == 0)
    {
        <p>No files yet.</p>
    }
    else
    {
        <ul>
            @foreach (var a in Attachments)
            {
                <li>
                    <a href="api/tickets/@TicketId/attachments/@a.Id" download="@a.FileName">@a.FileName</a>
                    (@Format.Size(a.SizeBytes)), added by @a.AuthorName <TimeAgo Utc="a.CreatedUtc" />
                    @if (a.IsInternal)
                    {
                        <strong>Internal:</strong><text> only staff see this.</text>
                    }
                    @if (CanRemove(a) && _removing != a.Id)
                    {
                        <button type="button" @onclick="() => StartRemoving(a.Id)" aria-label="Remove @a.FileName">Remove</button>
                    }
                    @if (_removing == a.Id)
                    {
                        <span role="alert">Remove @a.FileName? It can't be brought back.</span>
                        <button type="button" @onclick="() => Remove(a.Id)" disabled="@Api.Busy" aria-label="Yes, remove @a.FileName">Remove</button>
                        <button type="button" @onclick="StopRemoving">Not yet</button>
                    }
                </li>
            }
        </ul>
    }

    @if (!Finished && _settings is not null)
    {
        <div class="field">
            <label for="attach-file">Attach a file</label>
            <InputFile id="attach-file" OnChange="Upload" aria-describedby="attach-hint" />
            <span class="hint" id="attach-hint">@Hint()</span>
        </div>
        @if (IsStaff)
        {
            <div class="check">
                <input id="attach-internal" type="checkbox" @bind="_internal" />
                <label for="attach-internal">Internal file: only staff will see it</label>
            </div>
        }
    }
</section>

@code {
    [Parameter, EditorRequired] public long TicketId { get; set; }
    [Parameter, EditorRequired] public List<TicketAttachment> Attachments { get; set; } = [];
    [Parameter] public bool Finished { get; set; }
    [Parameter] public bool IsStaff { get; set; }
    [Parameter] public bool IsLead { get; set; }
    [Parameter] public long? MyId { get; set; }
    // The ticket page reloads the ticket when a file was added or removed.
    [Parameter] public EventCallback Changed { get; set; }

    private AttachmentSettings? _settings;
    private bool _internal;
    private long? _removing;

    protected override async Task OnInitializedAsync()
    {
        _settings = await Api.Get<AttachmentSettings>("api/attachment-settings");
    }

    private bool CanRemove(TicketAttachment a)
    {
        if (Finished) return false;
        return IsLead || a.AuthorId == MyId;
    }

    private string Hint()
    {
        var kinds = new List<string>();
        if (_settings!.AllowImages) kinds.Add("images");
        if (_settings.AllowPdf) kinds.Add("PDF");
        if (_settings.AllowOffice) kinds.Add("Word, Excel and PowerPoint files");
        if (_settings.AllowText) kinds.Add("text files (.txt, .log, .csv)");
        if (kinds.Count == 0) return "Files can't be attached right now.";
        return $"Up to {_settings.MaxSizeMb} MB: {string.Join(", ", kinds)}. The file is added as soon as you choose it.";
    }

    private async Task Upload(InputFileChangeEventArgs e)
    {
        var maxBytes = _settings!.MaxSizeMb * 1024L * 1024L;
        if (e.File.Size > maxBytes)
        {
            Notices.Error($"That file is larger than {_settings.MaxSizeMb} MB.");
            return;
        }

        var fileName = Uri.EscapeDataString(e.File.Name);
        var address = $"api/tickets/{TicketId}/attachments?fileName={fileName}&isInternal={_internal.ToString().ToLowerInvariant()}";
        await using var content = e.File.OpenReadStream(maxBytes);
        var added = await Api.Upload(address, content, "File added.");
        if (added) _internal = false;
        await Changed.InvokeAsync();
    }

    private void StartRemoving(long id)
    {
        _removing = id;
    }

    private void StopRemoving()
    {
        _removing = null;
    }

    private async Task Remove(long id)
    {
        await Api.Delete($"api/tickets/{TicketId}/attachments/{id}", "File removed.");
        _removing = null;
        await Changed.InvokeAsync();
    }
}
```

**`InputFile`** is Blazor's own file input. When a person picks a file, it calls `OnChange` with the file's details, and `OpenReadStream(maxBytes)` gives a stream to read it from. The `maxBytes` argument is a limit Blazor itself enforces (the default is 500 KB, which would refuse most screenshots), and the check just before it gives the person a plain sentence instead of an exception.

The check in `Upload` is a courtesy: it saves a long upload that the server would refuse. The server still checks, because a person (or a script) can skip our screen entirely. A rule on a screen only ever tells people early; the rule that protects lives in the API.

`Finished` hides the whole "attach" part for a closed or cancelled ticket, and `CanRemove` mirrors what `Ticket.RemoveAttachment` allows, so we do not offer a button that would fail. The API decides; the screen only hides what someone cannot do anyway.

Drop it into the ticket page, under the conversation or wherever the page reads best, and give it what it needs:

```razor
@* src/Yasda.Web/Pages/Tickets/TicketPage.razor (added, after the conversation) *@
    <TicketAttachments TicketId="_ticket.Id" Attachments="_ticket.Attachments" Finished="_ticket.IsFinished" IsStaff="IsStaff" IsLead="IsLead"
                       MyId="MyId" Changed="Load" />
```

`Changed="Load"` is the page's own reload method: after a file is added or removed, the page asks the API for the ticket again, and the list is fresh.

### The Admin page

```razor
@* src/Yasda.Web/Pages/Admin/Attachments.razor (new) *@
@page "/attachments"
@attribute [Authorize(Roles = Roles.Admin)]
@inject ApiClient Api

<PageTitle>Attachments · YASDA</PageTitle>

<PageHeader Title="Attachments">
    <Description>
        How big a file on a ticket may be, and which kinds are accepted. A file is checked by its content, not by what its name says,
        and programs, scripts and archives are never accepted.
    </Description>
</PageHeader>

@if (_settings is null)
{
    <p role="status">Loading…</p>
}
else
{
    <EditForm Model="this" OnSubmit="Save">
        <div class="field">
            <label for="max-size">Largest file, in MB</label>
            <InputNumber id="max-size" @bind-Value="_maxSizeMb" min="1" max="25" aria-describedby="max-size-hint" />
            <span class="hint" id="max-size-hint">From 1 to 25. A larger limit needs more disk space for the attachments folder.</span>
        </div>

        <fieldset>
            <legend>Kinds of file</legend>
            <div class="check">
                <InputCheckbox id="allow-images" @bind-Value="_allowImages" />
                <label for="allow-images">Images (PNG, JPEG, GIF, WebP)</label>
            </div>
            <div class="check">
                <InputCheckbox id="allow-pdf" @bind-Value="_allowPdf" />
                <label for="allow-pdf">PDF documents</label>
            </div>
            <div class="check">
                <InputCheckbox id="allow-office" @bind-Value="_allowOffice" />
                <label for="allow-office">Word, Excel and PowerPoint files</label>
            </div>
            <div class="check">
                <InputCheckbox id="allow-text" @bind-Value="_allowText" />
                <label for="allow-text">Text files and logs (.txt, .log, .csv)</label>
            </div>
        </fieldset>

        <p class="muted">Last changed by @_settings.UpdatedByName, <TimeAgo Utc="_settings.UpdatedUtc" />.</p>
        <div class="actions">
            <button type="submit" disabled="@Api.Busy">Save</button>
        </div>
    </EditForm>
}

@code {
    private AttachmentSettings? _settings;
    private int _maxSizeMb;
    private bool _allowImages, _allowPdf, _allowOffice, _allowText;

    protected override async Task OnInitializedAsync()
    {
        await Load();
    }

    private async Task Load()
    {
        var settings = await Api.Get<AttachmentSettings>("api/attachment-settings");
        if (settings is null) return;

        _settings = settings;
        _maxSizeMb = settings.MaxSizeMb;
        _allowImages = settings.AllowImages;
        _allowPdf = settings.AllowPdf;
        _allowOffice = settings.AllowOffice;
        _allowText = settings.AllowText;
    }

    // Whether or not it worked, show the settings as they are now: a refused change should not look saved.
    private async Task Save()
    {
        await Api.Put("api/attachment-settings",
            new { maxSizeMb = _maxSizeMb, allowImages = _allowImages, allowPdf = _allowPdf, allowOffice = _allowOffice, allowText = _allowText },
            "Saved.");
        await Load();
    }
}
```

And one line in the navigation, for Admins only, next to the other admin links:

```razor
@* src/Yasda.Web/Layout/NavMenu.razor (added, inside the Admin-only part) *@
            <li><NavItem Href="attachments">Attachments</NavItem></li>
```

### Attaching while filing a ticket

So far a requester files a ticket and then, on the ticket's own page, attaches a file. That works, and it is easy to miss: someone describing a printer problem expects to attach the photo *there*. The form should take files too.

There is one obstacle. The upload endpoint is `POST /api/tickets/{id}/attachments`: a file belongs to a ticket, so the ticket has to exist before a file can go anywhere. We keep the API as it is and let the form wait:

1. Choosing files only **remembers** them in the browser. Blazor hands us an `IBrowserFile` for each, which is a reference to the file on the person's computer, not a copy, so we read each one into memory right away. Nothing is sent yet.
2. Pressing "Send ticket" creates the ticket, and then uploads the files to it, one after another.
3. If a file fails (too big for the API's limit, a kind that is refused), the ticket still exists. We open its page with a message that names the files that did not go, and the person can try them again there.

Two small changes first. The ticket page already turns the Admin's switches into a sentence ("images, PDF, ..."); the form needs the same sentence, so it moves into `Format`, and the page uses it from there:

```csharp
// src/Yasda.Web/Shared/Format.cs (added; and add "using Yasda.Web.Models;" at the top)
    // The kinds of file an installation accepts, in words: "images, PDF, text files (.txt, .log, .csv)". Empty when nothing is accepted.
    public static string AttachmentKinds(AttachmentSettings settings)
    {
        var kinds = new List<string>();
        if (settings.AllowImages) kinds.Add("images");
        if (settings.AllowPdf) kinds.Add("PDF");
        if (settings.AllowOffice) kinds.Add("Word, Excel and PowerPoint files");
        if (settings.AllowText) kinds.Add("text files (.txt, .log, .csv)");
        return string.Join(", ", kinds);
    }
```

```razor
@* src/Yasda.Web/Shared/TicketAttachments.razor (changed: Hint) *@
    private string Hint()
    {
        var kinds = Format.AttachmentKinds(_settings!);
        if (kinds.Length == 0) return "Files can't be attached right now.";
        return $"Up to {_settings!.MaxSizeMb} MB: {kinds}. The file is added as soon as you choose it.";
    }
```

Now the form. Here is the whole page:

```razor
@* src/Yasda.Web/Pages/Tickets/NewTicket.razor (changed: the whole file) *@
@page "/tickets/new"
@inject ApiClient Api
@inject NavigationManager Nav
@inject IJSRuntime Js
@inject Notices Notices

<PageTitle>New ticket · YASDA</PageTitle>

<NavigationLock OnBeforeInternalNavigation="ctx => UnsavedChanges.ConfirmLeave(Js, ctx, Unsaved)" />

<PageHeader Title="New ticket">
    <Description>Your ticket goes to the service desk, and every answer appears on the ticket's own page.</Description>
</PageHeader>

<EditForm Model="this" OnSubmit="Send">
    <div class="field">
        <label for="subject">Subject</label>
        <InputText id="subject" @bind-Value="_subject" @bind-Value:after="SubjectWritten" maxlength="200" required aria-describedby="subject-hint" />
        <span class="hint" id="subject-hint">What's wrong, in one line. For example: Printer on the 3rd floor won't print.</span>
    </div>
    <SuggestedArticles Text="@_suggestFor" Heading="These articles may answer your question" />
    <div class="field">
        <label for="message">Details</label>
        <InputTextArea id="message" @bind-Value="_message" rows="8" maxlength="10000" required aria-describedby="message-hint" />
        <span class="hint" id="message-hint">What you tried, and since when.</span>
    </div>
    <div class="field">
        <label for="category">Category</label>
        <InputSelect id="category" @bind-Value="_category" aria-describedby="category-hint">
            <option value="">Not sure</option>
            @foreach (var c in _categories)
            {
                <option value="@c.Id">@c.Name</option>
            }
        </InputSelect>
        <span class="hint" id="category-hint">It decides which team answers. If you're not sure, a team lead will sort it.</span>
    </div>
    <div class="field">
        <label for="priority">Priority</label>
        <InputSelect id="priority" @bind-Value="_priority">
            @foreach (var p in TicketChoices.Priorities)
            {
                <option value="@p">@p</option>
            }
        </InputSelect>
    </div>
    @if (_settings is not null && Format.AttachmentKinds(_settings).Length > 0)
    {
        <div class="field">
            <label for="files">Attach files (optional)</label>
            <InputFile id="files" OnChange="FilesChosen" multiple aria-describedby="files-hint" />
            <span class="hint" id="files-hint">Up to @_settings.MaxSizeMb MB each. Choose more files to add to the list.</span>
        </div>
        @if (_files.Count > 0)
        {
            <ul class="file-list" aria-label="Files to attach">
                @foreach (var file in _files)
                {
                    <li>
                        <span>@file.Name <span class="muted">(@Format.Size(file.Bytes.Length))</span></span>
                        <button type="button" @onclick="() => RemoveFile(file)" aria-label="Remove @file.Name">Remove</button>
                    </li>
                }
            </ul>
        }
    }
    <div class="actions">
        <button type="submit" disabled="@Api.Busy">Send ticket</button>
    </div>
</EditForm>

@code {
    private string _subject = "", _message = "", _priority = "Normal", _category = "";
    // The subject once the person has finished typing it (the field reports a change when it loses focus): what suggestions are looked up for.
    private string _suggestFor = "";
    private List<Category> _categories = [];

    // The same limit the API holds (Ticket.MaxAttachments); the screen only says so before the API has to.
    private const int MostFiles = 20;
    private AttachmentSettings? _settings;
    private readonly List<ChosenFile> _files = [];

    // A chosen file is read into memory at once: the browser lets go of it when the field is used again.
    private sealed record ChosenFile(string Name, byte[] Bytes);

    private bool Unsaved => _subject.Length > 0 || _message.Length > 0 || _files.Count > 0;

    protected override async Task OnInitializedAsync()
    {
        var page = await Api.Get<PagedResult<Category>>("api/categories?pageSize=100");
        if (page is not null) _categories = page.Items;
        _settings = await Api.Get<AttachmentSettings>("api/attachment-settings");
    }

    private void SubjectWritten()
    {
        _suggestFor = _subject;
    }

    // Files stay in the browser until the ticket exists: a file belongs to a ticket, so it can't be uploaded sooner. Each choice
    // adds to the list.
    private async Task FilesChosen(InputFileChangeEventArgs e)
    {
        var maxBytes = _settings!.MaxSizeMb * 1024L * 1024L;
        foreach (var file in e.GetMultipleFiles(MostFiles))
        {
            if (_files.Count >= MostFiles)
            {
                Notices.Error($"A ticket takes up to {MostFiles} files.");
                return;
            }
            if (file.Size > maxBytes)
            {
                Notices.Error($"{file.Name} is larger than {_settings.MaxSizeMb} MB.");
                continue;
            }

            await using var stream = file.OpenReadStream(maxBytes);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            _files.Add(new ChosenFile(file.Name, copy.ToArray()));
        }
    }

    private void RemoveFile(ChosenFile file)
    {
        _files.Remove(file);
    }

    private async Task Send()
    {
        long? categoryId = null;
        if (long.TryParse(_category, out var chosen)) categoryId = chosen;

        var id = await Api.Create("api/tickets",
            new { subject = _subject.Trim(), message = _message.Trim(), priority = _priority, categoryId },
            "Ticket sent. We'll answer here.");
        if (id is null) return;

        // The ticket exists now, so the files can go to it, one after another. A file that fails does not undo the ticket.
        var failed = new List<string>();
        foreach (var file in _files)
        {
            using var content = new MemoryStream(file.Bytes);
            var address = $"api/tickets/{id}/attachments?fileName={Uri.EscapeDataString(file.Name)}&isInternal=false";
            if (!await Api.Upload(address, content)) failed.Add(file.Name);
        }

        _subject = "";   // sent: nothing left to lose on the way to the ticket's page
        _message = "";
        var attached = _files.Count - failed.Count;
        _files.Clear();
        if (failed.Count > 0)
            Notices.Error($"Your ticket was sent, but these files could not be attached: {string.Join(", ", failed)}. Open the ticket to try again.");
        else if (attached > 0)
            Notices.Success($"Ticket sent with {attached} file{(attached == 1 ? "" : "s")}. We'll answer here.");
        Nav.NavigateTo($"tickets/{id}");
    }
}
```

The list needs a little CSS, so each file is one ruled row with Remove on the right. The same block gives the file field some room around the browser's own button:

```css
/* src/Yasda.Web/wwwroot/css/app.css (add after .field-error or any rule you like) */
/* The files chosen for a ticket: one ruled row each, the name on the left and Remove on the right. */
.file-list {
    list-style: none;
    margin: 0 0 var(--gap-m);
    padding: 0;
}

.file-list li {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: var(--gap-m);
    padding: var(--gap-s) 0;
    border-bottom: var(--border);
}

/* The browser draws the file field's own button; room around it keeps it off the border. */
input[type="file"] {
    padding: var(--gap-s);
}
```

Four things in it are worth a sentence.

- **`<InputFile ... multiple>`** is the same Blazor file input as on the ticket page, with `multiple` so a person can choose several files at once. `OnChange` only fills a list, and the list is shown with a Remove button for each file, so a wrong choice is one click.
- **Each choice adds to the list, so we read the bytes at once.** A file field forgets the files of its earlier choice, and the `IBrowserFile`s of that choice stop working. Our first version kept those references; it passed a quick look and then threw when the ticket was sent, and the browser test caught it. So `FilesChosen` copies each file into a `byte[]` and keeps that. The cost is memory: twenty files of the largest size are about 200 MB in the browser, which a desktop browser holds, and the limits keep it from growing further.
- **The limits are checked twice.** The screen refuses a file over the size limit, or more than twenty files, before the person presses anything. The API still checks, because a screen can always be skipped (the same rule as on the ticket page).
- **A failed upload does not undo the ticket.** The loop collects the names of the files that did not go. The message about them is set after the loop because every call to the API replaces the last message, so a "Ticket sent" shown before the uploads would be gone by the time the page opens.

The cost: sending is now several requests, one for the ticket and one for each file, so a slow connection and big files make the button wait longer. `Api.Busy` keeps it disabled meanwhile, so a second click cannot send the ticket twice.

## How a request flows

```mermaid
sequenceDiagram
    participant P as Person
    participant S as Screen (InputFile)
    participant A as Upload endpoint
    participant H as Handler
    participant D as Disk
    participant DB as Database
    P->>S: chooses screenshot.png
    S->>S: too big? stop early
    S->>A: POST ...?fileName=screenshot.png (octet-stream)
    A->>A: content type must be octet-stream, else 415
    A->>H: stream, name, ticket id
    H->>DB: can this person see the ticket?
    H->>H: read, stopping at the limit
    H->>H: sniff the bytes, check the name and the switches
    H->>H: scan (if a scanner is set up)
    H->>H: ticket.AddAttachment (internal? twenty? finished?)
    H->>D: save under a generated name
    H->>DB: save the row
    H-->>S: 201 with the attachment's id
    S->>S: reload the ticket, show the list
```

## Mistakes to avoid

- Trusting the file's name or the content type the browser sent. Neither is evidence of anything.
- Using the person's file name as a path, or part of one. The stored name is a `Guid`.
- Keeping the folder inside `wwwroot`. Static-file middleware would serve every upload by its address.
- Accepting a multipart form "because that's how uploads work". It drags in antiforgery, and the raw body needs none.
- Letting files through when the scanner is down. "Unavailable" must mean "refused".
- Reading the whole body before checking its size. Stop at the limit.
- Writing the row first. A crash then leaves a download that can never work.
- Answering "403, you may not" for a file the person should not even know exists. Answer "no such file".
- Hiding the rule only on the screen. The screen's check is a courtesy; the API's is the rule.

## 8. Prove it: files, and the edges around them

Three kinds of test today: unit tests for the sniffer, the ticket and the scanner (no database, no server); integration tests through the real API; and browser tests through the real screens. Run the unit tests first. They take a second.

### The sniffer, and what it refuses

The tests build the smallest file that starts the way the real format does. This one is the heart of the lesson:

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/FileSnifferTests.cs
    [Fact]
    public void A_file_that_is_not_what_its_name_says_is_refused()
    {
        var program = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 };   // a Windows program starts with "MZ"

        FileSniffer.Identify(program, "picture.png").Should().BeNull();
        FileSniffer.Identify(Png, "picture.pdf").Should().BeNull();
        FileSniffer.Identify(Png, "picture.exe").Should().BeNull();
    }
```

It proves three things: a program renamed `.png` is refused, a real PNG called `.pdf` is refused (the name has to fit), and a real PNG called `.exe` is refused too.

**Make it fail once.** In `Named`, delete the line `if (!extensions.Contains(extension)) return null;`. Run the test. It fails on the second line, because a PNG called `picture.pdf` is now accepted. Put the line back.

### The ticket

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/AttachmentTests.cs
    [Fact]
    public void A_ticket_holds_at_most_twenty_files()
    {
        var ticket = NewTicket();
        for (var i = 0; i < Ticket.MaxAttachments; i++)
            Attach(ticket, Requester);

        CodeOf(() => Attach(ticket, Requester)).Should().Be(TicketsErrors.TooManyAttachments);
    }
```

### The scanner, against a stand-in

To test a conversation over TCP without ClamAV, a tiny fake server speaks the other side. It accepts one connection, reads until the zero-length chunk, answers, and hands back what it received. The test then checks the *format* of what our client sent:

```csharp
// tests/Yasda.Modules.Tickets.UnitTests/ClamAvScannerTests.cs
    [Fact]
    public async Task A_clean_answer_means_clean_and_the_file_is_sent_in_the_instream_format()
    {
        var (port, received) = await StartFakeClamdAsync("stream: OK");

        var result = await new ClamAvScanner("127.0.0.1", port).ScanAsync(File, CancellationToken.None);

        result.Should().Be(ScanResult.Clean);
        var sent = await received;
        Encoding.ASCII.GetString(sent, 0, 10).Should().Be("zINSTREAM\0");
        sent[10..14].Should().Equal(0, 0, 0, (byte)File.Length);   // the chunk's length, four bytes, big-endian
        sent[14..(14 + File.Length)].Should().Equal(File);
    }
```

`StartFakeClamdAsync` is in the same file in the reference build: `TcpListener` on port `0` (any free port), one accepted connection, a loop that reads until the last four bytes are zero, then the answer and a zero byte. It is about twenty lines and nothing you have not seen. **Make it fail once:** change `BigEndian` to write the length in the other byte order, and watch `sent[10..14]` stop matching.

### Through the API

The integration tests use the factory from lesson 05, and the file store needs its own folder per run. In `CustomWebAppFactory`, add:

```csharp
// tests/Yasda.Integration.Tests/CustomWebAppFactory.cs (added)
    // Where this run's attachments are stored; removed when the run ends.
    public string AttachmentsDirectory { get; } = Path.Combine(Path.GetTempPath(), $"yasda-test-attachments-{Guid.NewGuid():N}");
```

```csharp
// tests/Yasda.Integration.Tests/CustomWebAppFactory.cs (added: first in InitializeAsync, then in DisposeAsync, then in ConfigureWebHost)
        // The store makes the folder when the first file arrives; a test that counts files first must find it there.
        Directory.CreateDirectory(AttachmentsDirectory);
        // ...
        if (Directory.Exists(AttachmentsDirectory)) Directory.Delete(AttachmentsDirectory, recursive: true);
        // ...
        builder.UseSetting("Attachments:Directory", AttachmentsDirectory);
```

Now the two tests that teach something new. The first proves the decision of the lesson:

```csharp
// tests/Yasda.Integration.Tests/AttachmentTests.cs
    [Fact]
    public async Task Only_a_raw_body_is_accepted_not_a_form()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        var asText = await Upload(requester, id, "a.png", Png, contentType: "text/plain");
        var asForm = await Upload(requester, id, "a.png", Png, contentType: "multipart/form-data");

        asText.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        asForm.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
    }
```

**Make it fail once:** delete the `if (request.ContentType != ...)` lines from the endpoint. Both requests now reach the handler (and are saved as PNGs). Put them back.

The second proves where the files go. It sends a name full of `../` and checks the folder:

```csharp
// tests/Yasda.Integration.Tests/AttachmentTests.cs
    [Fact]
    public async Task A_file_is_stored_under_a_generated_name_outside_the_database_and_the_web_root()
    {
        var requester = await factory.ClientFor(Requester);
        var id = await FileTicket(requester);

        await UploadOk(requester, id, "../../secret name.png", Png);

        var stored = Directory.GetFiles(factory.AttachmentsDirectory);
        stored.Should().NotBeEmpty();
        foreach (var path in stored)
            Guid.TryParseExact(Path.GetFileName(path), "N", out _).Should().BeTrue($"{path} should be named by a generated id");
    }
```

The rest of the edge cases are in the reference build. Here is every one, and why it matters:

| Test | Why it matters |
|---|---|
| `FileSnifferTests.A_png_is_an_image` | The plainest case, so a break here is obvious |
| `A_jpeg_may_be_called_jpg_or_jpeg` | One kind, two extensions, any letter case |
| `A_gif_and_a_webp_are_images` | WebP's signature is split in two places |
| `A_pdf_is_a_pdf` | The signature is text |
| `A_word_file_is_a_zip_with_content_types_and_a_word_folder` | Office files are ZIPs; this is how we recognize one |
| `An_excel_file_and_a_powerpoint_file_are_told_apart_by_their_folders` | `xl/` and `ppt/`, not the name |
| `An_ordinary_zip_is_an_archive_and_is_refused` | No `[Content_Types].xml`, so no |
| `Bytes_that_only_start_like_a_zip_are_refused_without_a_crash` | A broken ZIP must be a refusal, not a 500 |
| `The_old_office_formats_are_told_by_their_names` | The bytes say only "old Office file" |
| `Text_and_logs_are_accepted_as_text` | `.txt`, `.log`, `.csv` with valid UTF-8 |
| `Binary_data_with_a_zero_byte_is_not_text` | A zero byte means binary, whatever the name |
| `Bytes_that_are_not_valid_utf8_are_not_text` | A binary file renamed `.txt` |
| `A_script_is_text_too_but_its_name_is_not_accepted` | `run.sh`, `x.ps1` and `a.html` with valid text inside are refused by their names |
| `AttachmentTests.Only_the_last_part_of_a_file_name_is_kept` | A sent path such as `../../secret.png` is cut to its last part |
| `AttachmentTests.A_file_is_added_to_the_ticket_and_touches_it` | Touching `UpdatedUtc` is what makes two changes collide |
| `A_requester_cannot_add_an_internal_file` | The domain says so, not only the screen |
| `Staff_can_add_an_internal_file` | The other side of it |
| `A_cancelled_ticket_takes_no_more_files` | A finished ticket is closed to change |
| `The_person_who_added_a_file_can_remove_it` | The author may |
| `Someone_else_cannot_remove_it_but_a_team_lead_can` | Only the author or a lead |
| `A_file_that_is_not_there_is_not_found` | An unknown id is "no such file", not a crash |
| `A_requester_cannot_even_find_an_internal_file` | Hidden files are not found, not forbidden |
| `New_settings_allow_ten_megabytes_of_every_kind` | The defaults |
| `Each_kind_can_be_switched_off` | Each switch changes only its kind |
| `ClamAvScannerTests.A_found_answer_means_infected` | `FOUND` is a refusal |
| `An_error_answer_means_the_scanner_could_not_say` | An error is not "clean" |
| `Nobody_listening_means_the_scanner_is_unavailable` | A dead scanner refuses, it does not wave files through |
| `Without_a_scanner_set_up_everything_is_clean` | The default setup scans nothing |
| `Integration: A_file_is_added_listed_and_downloaded_with_safe_headers` | The round trip, and the `attachment` disposition. The reference build's version also checks `X-Content-Type-Options: nosniff`; leave that one line out until lesson 32, which adds the header |
| `A_program_renamed_to_png_is_refused` | The sniffer, end to end, with its error code |
| `A_script_is_refused_even_though_it_is_text` | `run.sh` is valid text and still refused |
| `A_log_and_a_word_file_are_accepted` | Two kinds that should pass |
| `An_empty_file_is_refused` | `TICKETS-0019` |
| `A_file_over_the_limit_is_refused_and_one_at_the_limit_is_not` | The boundary, both sides |
| `A_kind_the_admin_switched_off_is_refused` | The switches reach the upload |
| `A_ticket_takes_twenty_files_and_no_more` | The twenty limit, through the API |
| `Another_requester_cannot_see_add_download_or_remove_files_on_the_ticket` | Isolation: someone else's ticket is a 404 |
| `An_internal_file_is_hidden_from_the_requester` | In the list and for the download |
| `Only_the_one_who_added_a_file_or_a_team_lead_can_remove_it` | Who may remove |
| `Removing_a_file_deletes_it_from_the_folder_too` | No orphan files |
| `A_file_without_a_name_is_a_bad_request` | The validator |
| `Everyone_signed_in_can_read_the_limits_but_only_an_admin_changes_them` | Reading is open; changing is Admin only |
| `Signed_out_nobody_gets_a_file` | A 401 for every attachment endpoint |

### Through the screens

Browser tests find things by role and name, as in lesson 06. The one that teaches something new is the first. Playwright's `SetInputFilesAsync` fills the file input without opening a dialog:

```csharp
// tests/Yasda.Web.UiTests/AttachmentUiTests.cs
    [UiFact]
    public async Task A_requester_attaches_a_file_sees_it_listed_and_removes_it_after_confirming()
    {
        var page = await FileTicket("Printer shows an error code");

        await page.GetByLabel("Attach a file").SetInputFilesAsync(File("screenshot.png", Png));
        await Expect(StatusSaying(page, "File added.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "screenshot.png" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove screenshot.png" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("It can't be brought back.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Not yet" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "screenshot.png" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove screenshot.png" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Yes, remove screenshot.png" }).ClickAsync();
        await Expect(StatusSaying(page, "File removed.")).ToBeVisibleAsync();
        await Expect(page.GetByText("No files yet.")).ToBeVisibleAsync();
    }
```

Filing with files is its own pair of tests. The first chooses two files, takes one back and sends; the second sends a file that does not match its name:

```csharp
// tests/Yasda.Web.UiTests/AttachmentUiTests.cs
    // A requester attaches while filing: the files wait in the form, can be taken back, and go to the ticket once it exists.
    [UiFact]
    public async Task A_requester_attaches_files_while_filing_a_ticket_and_can_take_one_back()
    {
        var subject = $"Printer jam with a photo {Guid.NewGuid():N}";
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();
        await page.GetByLabel("Subject", new() { Exact = true }).FillAsync(subject);
        await page.GetByLabel("Details", new() { Exact = true }).FillAsync("The paper folds in the middle.");

        // Two separate choices: the second adds to the list, it does not replace it.
        await page.GetByLabel("Attach files").SetInputFilesAsync(File("screenshot.png", Png));
        var list = page.GetByRole(AriaRole.List, new() { Name = "Files to attach" });
        await Expect(list.GetByText("screenshot.png")).ToBeVisibleAsync();
        await page.GetByLabel("Attach files").SetInputFilesAsync(File("error.log", "Paper jam in tray 2"u8.ToArray()));
        await Expect(list.GetByText("error.log")).ToBeVisibleAsync();
        await Expect(list.GetByText("screenshot.png")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove error.log" }).ClickAsync();
        await Expect(list.GetByText("error.log")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send ticket" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = subject })).ToBeVisibleAsync();
        await Expect(StatusSaying(page, "Ticket sent with 1 file.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "screenshot.png" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "error.log" })).ToHaveCountAsync(0);
    }

    // A refused file does not undo the ticket: it is sent, and the person is told which file did not go.
    [UiFact]
    public async Task A_refused_file_still_sends_the_ticket_and_names_the_file()
    {
        var subject = $"Holiday photos {Guid.NewGuid():N}";
        var page = await SignIn("requester@yasda.local");
        await MainNav(page).GetByRole(AriaRole.Link, new() { Name = "New ticket" }).ClickAsync();
        await page.GetByLabel("Subject", new() { Exact = true }).FillAsync(subject);
        await page.GetByLabel("Details", new() { Exact = true }).FillAsync("See the attached files.");

        await page.GetByLabel("Attach files").SetInputFilesAsync([File("good.png", Png), File("holiday.png", [0x4D, 0x5A, 0x90, 0x00, 0x03])]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send ticket" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = subject })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("these files could not be attached: holiday.png");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "good.png" })).ToBeVisibleAsync();
```

**Make it fail once.** In `FilesChosen`, delete the line `await stream.CopyToAsync(copy);`. The files are listed but empty, so the API refuses them and the first test fails: the page says "these files could not be attached" instead of "Ticket sent with 1 file". Put the line back.

The other three browser tests are in the reference build:

| Test | Why it matters |
|---|---|
| `A_file_that_is_not_what_its_name_says_is_refused_with_its_code` | The person sees `TICKETS-0021` and its page, not a crash |
| `An_internal_file_is_seen_by_staff_and_not_by_the_requester` | Two people, two contexts, one ticket |
| `An_admin_lowers_the_limit_and_switches_a_kind_off` | The Admin page changes what the upload form says |

The `FormatTests` also gained a small test for `Format.Size` in the reference build, in the same table style as before.

## Let's run it!

```bash
dotnet build Yasda.slnx
dotnet test --solution Yasda.slnx
dotnet run --project src/Yasda.Api
```

Sign in as `requester@yasda.local` and file a ticket. On the ticket page, under "Files", choose a screenshot. You should see "File added." and the file in the list with its size. Click its name: your browser saves it instead of opening it. Open the folder `attachments/` in the API's project folder: one file, named by 32 characters, nothing like `screenshot.png`.

Now try to break it. Rename any `.exe` or `.sh` file to `holiday.png` and attach it: you get "That kind of file isn't accepted", with the code `TICKETS-0021`. Sign in as `admin@yasda.local`, open "Attachments", switch off "Images" and save. Back on the ticket, try the screenshot again. It is refused, and the hint under the file field no longer lists images.

To try the scanner, you need ClamAV running; lesson 33 starts it as a container, and then `ClamAv__Host=localhost` on the API turns it on. Without it, every file is scanned by `NoVirusScanner`, which says "clean" to everything.

## Let's check!

1. Why do we decide the kind of file from its bytes, and not from its name or the content type?
2. Why must a file's name still fit its kind, after the bytes have said "this is text"?
3. Why is the stored name a `Guid`, and not the person's file name?
4. Why is the upload a raw `application/octet-stream` body and not a form?
5. In the upload handler, why does the file go to disk *before* the row, and in the remove handler the row goes *before* the file?
6. What happens to an upload when a virus scanner is set up but does not answer, and why?
7. Why does `ReadAsync` stop as soon as the body passes the limit?
8. Why does `Ticket.RemoveAttachment` return `null`, not an error, for an internal file a requester asks about?
9. Where does the rule "a requester never sees internal files" live, and why there?
10. Why does the screen check the file's size when the server checks it too?
11. What does `Content-Disposition: attachment` protect against, and which header will lesson 32 add alongside it?

And that's where this lesson ends. A ticket can carry a screenshot, a log or a report, and everything a stranger sends us is checked by what it is, stored under a name we chose, and handed back as a download. Next time, we make all of it findable: full-text search over tickets and articles, and suggestions that appear while someone types a new ticket. Good luck, developer!

---

← [Lesson 27 — A different SLA for a category](27-category-sla.md) · Next: [Lesson 29 — Search: finding tickets and articles, and answers before a ticket exists](29-search.md) →
