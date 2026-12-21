using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace Cs2Shot.Parity;

/// <summary>
/// Minimal VConsole2 TCP client for sending console commands to a locally running CS2
/// launched with "-insecure -vconport 29000" (zero code injection).
/// Used for parity verification against live CS2.
/// </summary>
public sealed class VConsole2Client : IDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;

    public VConsole2Client(string host = "127.0.0.1", int port = 29000, int timeoutMs = 5000)
    {
        var client = new TcpClient
        {
            ReceiveTimeout = timeoutMs,
            SendTimeout = timeoutMs
        };
        try
        {
            client.Connect(host, port);
            _stream = client.GetStream();
            _client = client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public void SendCommand(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var cmdBytes = Encoding.UTF8.GetBytes(command + "\0");
        // VConsole2 packet header (protocol 212):
        // 4-byte ASCII tag ("CMND"), 2-byte BE version (212), 4-byte BE total length, 2-byte BE handle.
        var totalLen = 12 + cmdBytes.Length;
        var packet = new byte[totalLen];
        packet[0] = (byte)'C';
        packet[1] = (byte)'M';
        packet[2] = (byte)'N';
        packet[3] = (byte)'D';
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4, 2), 212);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(6, 4), (uint)totalLen);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(10, 2), 0);
        Buffer.BlockCopy(cmdBytes, 0, packet, 12, cmdBytes.Length);

        _stream.Write(packet, 0, packet.Length);
        _stream.Flush();
    }

    public void PositionCamera(float x, float y, float z, float pitch, float yaw, float roll = 0.0f)
    {
        SendCommand("sv_cheats 1");
        SendCommand("noclip");
        SendCommand(FormattableString.Invariant($"setpos_exact {x:F4} {y:F4} {z:F4}; setang_exact {pitch:F4} {yaw:F4} {roll:F4}"));
    }

    public void Dispose()
    {
        _stream.Dispose();
        _client.Dispose();
    }
}
