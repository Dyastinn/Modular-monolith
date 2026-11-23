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
