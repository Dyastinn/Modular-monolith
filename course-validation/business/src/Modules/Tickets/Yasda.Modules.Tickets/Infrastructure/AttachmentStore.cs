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
