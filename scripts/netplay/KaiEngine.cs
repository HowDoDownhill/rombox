using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Stands in for the XLink Kai program, for emulators that hand their console's Ethernet frames to it.
// The frames go over a LanTunnel to the other players of the lobby. Kai itself isn't needed.
//
// The emulator talks to it at one address, a UDP datagram for each message:
//   connect;<id>;...      from the emulator, answered with connected;<id>;
//   e;e;<frame>           an Ethernet frame, both ways
//   disconnect;...        from the emulator as it closes
//
// To the tunnel this is the game: it sends bare frames to the other players' addresses and gets theirs back.
public sealed class KaiEngine : IDisposable
{
    public const int Port = 34523;
    private const int HeaderLength = 4;
    private const int AddressLength = 6;
    private const int ShortestFrame = 14;
    private const int LongestFrame = 1600;

    private static readonly byte[] FrameHeader = Encoding.ASCII.GetBytes("e;e;");

    private readonly Socket emulatorSide;
    private readonly Socket playerSide;
    private readonly IPEndPoint[] players;
    // Which player has the console with this network address.
    private readonly ConcurrentDictionary<long, IPEndPoint> playersByConsole = new();
    private readonly CancellationTokenSource stopping = new();
    private readonly Action<string> log;
    private volatile IPEndPoint emulator;

    public KaiEngine(LanTunnel tunnel, int gamePort, Action<string> log)
    {
        this.log = log ?? (_ => { });
        players = tunnel.OtherAddresses.Select(address => new IPEndPoint(IPAddress.Parse(address), gamePort)).ToArray();

        try
        {
            emulatorSide = LanTunnel.OpenSocket(new IPEndPoint(IPAddress.Parse(tunnel.UnusedAddress), Port));
            playerSide = LanTunnel.OpenSocket(new IPEndPoint(IPAddress.Loopback, 0));
        }
        catch
        {
            Dispose();
            throw;
        }

        _ = Task.Run(() => Receive(emulatorSide, TakeFromEmulator));
        _ = Task.Run(() => Receive(playerSide, TakeFromPlayer));
    }

    private async Task Receive(Socket socket, Action<IPEndPoint, byte[], int> take)
    {
        byte[] buffer = new byte[LongestFrame + HeaderLength];
        var anyone = new IPEndPoint(IPAddress.Any, 0);

        while (!stopping.IsCancellationRequested)
        {
            try
            {
                SocketReceiveFromResult result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, anyone, stopping.Token).ConfigureAwait(false);
                take((IPEndPoint)result.RemoteEndPoint, buffer, result.ReceivedBytes);
            }
            catch (Exception) when (stopping.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException)
            {
                // Longer than any frame, or the emulator closed.
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    private void TakeFromEmulator(IPEndPoint from, byte[] message, int length)
    {
        if (!IPAddress.IsLoopback(from.Address))
        {
            return;
        }

        if (length >= HeaderLength + ShortestFrame && message.AsSpan(0, HeaderLength).SequenceEqual(FrameHeader))
        {
            var frame = message.AsMemory(HeaderLength, length - HeaderLength);
            bool isForOne = (frame.Span[0] & 1) == 0;

            if (isForOne && playersByConsole.TryGetValue(ConsoleAt(frame.Span, 0), out IPEndPoint receiver))
            {
                playerSide.SendTo(frame.Span, SocketFlags.None, receiver);
                return;
            }

            foreach (IPEndPoint player in players)
            {
                playerSide.SendTo(frame.Span, SocketFlags.None, player);
            }

            return;
        }

        string text = Encoding.ASCII.GetString(message, 0, Math.Min(length, 255));

        if (text.StartsWith("connect;", StringComparison.Ordinal))
        {
            emulator = from;
            emulatorSide.SendTo(Encoding.ASCII.GetBytes($"connected;{text.Split(';')[1]};"), SocketFlags.None, from);
            log("the console here is connected.");
        }
        else if (text.StartsWith("disconnect;", StringComparison.Ordinal))
        {
            emulator = null;
        }
    }

    private void TakeFromPlayer(IPEndPoint from, byte[] frame, int length)
    {
        IPEndPoint receiver = emulator;

        if (length < ShortestFrame || length > LongestFrame || !players.Contains(from))
        {
            return;
        }

        playersByConsole[ConsoleAt(frame, AddressLength)] = from;

        if (receiver == null)
        {
            return;
        }

        byte[] message = new byte[HeaderLength + length];
        FrameHeader.CopyTo(message, 0);
        Array.Copy(frame, 0, message, HeaderLength, length);
        emulatorSide.SendTo(message, SocketFlags.None, receiver);
    }

    private static long ConsoleAt(ReadOnlySpan<byte> frame, int start)
    {
        long address = 0;

        foreach (byte part in frame.Slice(start, AddressLength))
        {
            address = (address << 8) | part;
        }

        return address;
    }

    public void Dispose()
    {
        stopping.Cancel();
        emulatorSide?.Dispose();
        playerSide?.Dispose();
    }
}
