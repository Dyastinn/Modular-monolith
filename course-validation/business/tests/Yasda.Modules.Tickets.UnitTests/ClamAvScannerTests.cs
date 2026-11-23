using System.Net;
using System.Net.Sockets;
using System.Text;
using AwesomeAssertions;
using Yasda.Modules.Tickets.Infrastructure;

namespace Yasda.Modules.Tickets.UnitTests;

// The scanner talks to ClamAV over TCP. A tiny stand-in server speaks the other side, so the real conversation is tested.
public class ClamAvScannerTests
{
    private static readonly byte[] File = Encoding.UTF8.GetBytes("a file with some content");

    // Accepts one connection, reads everything up to the zero-length chunk, answers with `answer`, and returns what it was sent.
    private static async Task<(int Port, Task<byte[]> Received)> StartFakeClamdAsync(string answer)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var received = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var everything = new MemoryStream();
            var buffer = new byte[4096];
            // The conversation ends with four zero bytes (the zero-length chunk).
            while (!EndsWithFourZeros(everything))
            {
                var read = await stream.ReadAsync(buffer);
                if (read == 0) break;
                everything.Write(buffer, 0, read);
            }
            await stream.WriteAsync(Encoding.UTF8.GetBytes(answer + "\0"));
            listener.Stop();
            return everything.ToArray();
        });
        await Task.Yield();
        return (port, received);
    }

    private static bool EndsWithFourZeros(MemoryStream stream)
    {
        var bytes = stream.ToArray();
        if (bytes.Length < 4) return false;
        return bytes[^1] == 0 && bytes[^2] == 0 && bytes[^3] == 0 && bytes[^4] == 0;
    }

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

    [Fact]
    public async Task A_found_answer_means_infected()
    {
        var (port, _) = await StartFakeClamdAsync("stream: Eicar-Test-Signature FOUND");

        var result = await new ClamAvScanner("127.0.0.1", port).ScanAsync(File, CancellationToken.None);

        result.Should().Be(ScanResult.Infected);
    }

    [Fact]
    public async Task An_error_answer_means_the_scanner_could_not_say()
    {
        var (port, _) = await StartFakeClamdAsync("INSTREAM size limit exceeded. ERROR");

        var result = await new ClamAvScanner("127.0.0.1", port).ScanAsync(File, CancellationToken.None);

        result.Should().Be(ScanResult.Unavailable);
    }

    [Fact]
    public async Task Nobody_listening_means_the_scanner_is_unavailable()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();   // the port is free again: connecting is refused

        var result = await new ClamAvScanner("127.0.0.1", port).ScanAsync(File, CancellationToken.None);

        result.Should().Be(ScanResult.Unavailable);
    }

    [Fact]
    public async Task Without_a_scanner_set_up_everything_is_clean()
    {
        var result = await new NoVirusScanner().ScanAsync(File, CancellationToken.None);

        result.Should().Be(ScanResult.Clean);
    }
}
