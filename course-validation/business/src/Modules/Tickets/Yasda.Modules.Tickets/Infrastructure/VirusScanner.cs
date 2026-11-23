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
