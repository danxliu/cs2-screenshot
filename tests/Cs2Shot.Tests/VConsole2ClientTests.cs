using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Cs2Shot.Parity;
using Xunit;

namespace Cs2Shot.Tests;

public sealed class VConsole2ClientTests
{
    [Fact]
    public async Task SendsCommandsWithProtocol212Framing()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new VConsole2Client("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
        using var stream = socket.GetStream();

        client.SendCommand("demo_info");
        Assert.Equal("demo_info", await ReadCommandAsync(stream, timeout.Token));
        client.SendCommand("demo_goto 128 0 1");
        Assert.Equal("demo_goto 128 0 1", await ReadCommandAsync(stream, timeout.Token));
    }

    private static async Task<string> ReadCommandAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[12];
        await stream.ReadExactlyAsync(header, cancellationToken);
        Assert.Equal("CMND", Encoding.ASCII.GetString(header, 0, 4));
        Assert.Equal(212, BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4, 2)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(10, 2)));
        var length = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(6, 4));
        Assert.InRange(length, 13u, 4096u);
        var body = new byte[length - header.Length];
        await stream.ReadExactlyAsync(body, cancellationToken);
        Assert.Equal(0, body[^1]);
        return Encoding.UTF8.GetString(body, 0, body.Length - 1);
    }
}
