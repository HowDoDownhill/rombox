using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

// Carries a game's local network play between the players of a lobby, over one UDP port of the
// host. No driver and no network adapter is involved.
//
// Every player has a number, 1 for the host, and with it the loopback address 127.77.0.<number>.
// The game is told to use its own player's address. For every other player this class listens on
// that player's address and the game's ports. What the game sends there goes to that player's
// GillCube, which hands it to the game there from the sender's address. So each game sees the
// others at the same addresses on every PC, also where the game writes addresses into its data.
//
// Guests reach each other through the host. Everything on the way is sealed with the lobby's key.
//
// An emulator that carries a console's whole network can listen on a port of its own choice and send
// from 127.0.0.1. With findsGame on, the game is wherever its last datagram came from, and everyone
// uses the one game port as the address of the other players. Some games stay silent until another
// player asks for them. ExpectGameAt says where such a game will be.
public sealed class LanTunnel : IDisposable
{
    public static readonly int DefaultPort = 55470 + TestPorts.Shift;
    public const int HostNumber = 1;
    public const int MaxPlayers = 24;
    public const int KeyLength = 32;

    // A UDP datagram above roughly 1400 bytes gets split on the way, and some routers drop the
    // pieces. Longer ones are cut here and put together again on the other side.
    private const int MaxPieceLength = 1200;
    private const int MaxDatagramLength = 65507;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int DataHeaderLength = 11;
    private const int MaxExtraPorts = 32;
    private const int MaxUnfinishedDatagrams = 64;

    private static readonly TimeSpan HelloInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(10);

    private enum Kind : byte { Hello = 1, Welcome = 2, Data = 3, Bye = 4, Stream = 5 }

    // Messages for LanStreams: kind, sender, receiver and its own bytes. They only go between a guest and the host.
    internal const byte StreamKind = (byte)Kind.Stream;
    internal Action<int, byte[]> StreamReceived { get; set; }
    internal Action<int> PlayerLeft { get; set; }

    public class PlayerStatus
    {
        public int Number { get; init; }
        public bool IsConnected { get; init; }
        public double PingMilliseconds { get; init; }
    }

    private class Remote
    {
        public IPEndPoint EndPoint;
        public long LastHeardTicks;
        public double PingMilliseconds;
    }

    private class UnfinishedDatagram
    {
        public byte[][] Pieces;
        public int Missing;
        public long StartedTicks;
    }

    private readonly Socket outside;
    private readonly IPEndPoint hostEndPoint;
    private readonly byte[] key;
    private readonly int subnet;
    private readonly byte[] range;
    private readonly int[] otherPlayers;
    private readonly Action<string> log;
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<int, Remote> remotes = new();
    private readonly ConcurrentDictionary<(int Player, int Port), Socket> gameSockets = new();
    private readonly ConcurrentDictionary<int, bool> localGamePorts = new();
    private readonly Dictionary<(int Player, ushort Id), UnfinishedDatagram> unfinished = new();
    private readonly byte[] noncePrefix = RandomNumberGenerator.GetBytes(4);
    private long nonceCounter;
    private int datagramCounter;
    private long datagramsSent;
    private long datagramsReceived;
    private int isDisposed;
    private readonly bool findsGame;
    private volatile IPEndPoint foundGame;

    public int LocalNumber { get; }
    public bool IsHost => LocalNumber == HostNumber;
    public string LocalAddress => AddressOf(LocalNumber).ToString();
    public string HostAddress => AddressOf(HostNumber).ToString();
    // An address of this session that no player has.
    public string UnusedAddress => AddressOf(255).ToString();
    public int Subnet => subnet;
    public string[] OtherAddresses => otherPlayers.Select(player => AddressOf(player).ToString()).ToArray();
    public int Port => ((IPEndPoint)outside.LocalEndPoint).Port;
    public long DatagramsSent => Interlocked.Read(ref datagramsSent);
    public long DatagramsReceived => Interlocked.Read(ref datagramsReceived);

    public static byte[] CreateKey() => RandomNumberGenerator.GetBytes(KeyLength);

    // players are the numbers of everyone in the session, the host included.
    public static LanTunnel Host(int port, byte[] key, IEnumerable<int> players, IEnumerable<int> gamePorts, Action<string> log = null, int subnet = 0, bool findsGame = false, byte[] range = null)
    {
        return new LanTunnel(null, port, key, HostNumber, players, gamePorts, log, subnet, findsGame, range);
    }

    public static LanTunnel Join(IPEndPoint host, byte[] key, int localNumber, IEnumerable<int> players, IEnumerable<int> gamePorts, Action<string> log = null, int subnet = 0, bool findsGame = false, byte[] range = null)
    {
        return new LanTunnel(host ?? throw new ArgumentNullException(nameof(host)), 0, key, localNumber, players, gamePorts, log, subnet, findsGame, range);
    }

    // subnet is the third number of the addresses. Only a test with several players on one PC changes it.
    // range is the first three numbers, for a game that only takes certain loopback addresses.
    private LanTunnel(IPEndPoint host, int port, byte[] key, int localNumber, IEnumerable<int> players, IEnumerable<int> gamePorts, Action<string> log, int subnet, bool findsGame, byte[] range)
    {
        if (key == null || key.Length != KeyLength)
        {
            throw new ArgumentException("the key has the wrong length", nameof(key));
        }

        int[] allPlayers = players.Distinct().ToArray();

        if (localNumber < 1 || allPlayers.Length > MaxPlayers || allPlayers.Any(player => player < 1 || player > 254) || !allPlayers.Contains(localNumber) || !allPlayers.Contains(HostNumber))
        {
            throw new ArgumentException("the players' numbers are wrong", nameof(players));
        }

        this.key = key;
        this.log = log ?? (_ => { });
        this.subnet = subnet;
        this.range = range ?? new[] { (byte)127, (byte)77, (byte)subnet };
        this.findsGame = findsGame;
        hostEndPoint = host;
        LocalNumber = localNumber;
        otherPlayers = allPlayers.Where(player => player != localNumber).OrderBy(player => player).ToArray();

        try
        {
            outside = OpenSocket(new IPEndPoint(TestPorts.IsLocalOnly ? IPAddress.Loopback : IPAddress.Any, port));

            foreach (int gamePort in gamePorts.Distinct())
            {
                localGamePorts[gamePort] = true;

                foreach (int player in otherPlayers)
                {
                    OpenGameSocket(player, gamePort);
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }

        _ = Task.Run(ReceiveFromOutside);
        _ = Task.Run(KeepAlive);
    }

    public void ExpectGameAt(int port)
    {
        foundGame = new IPEndPoint(IPAddress.Loopback, port);
    }

    public PlayerStatus[] Snapshot()
    {
        return otherPlayers.Select(player =>
        {
            // A guest hears about the other guests only through their games' traffic.
            remotes.TryGetValue(IsHost ? player : HostNumber, out Remote remote);

            return new PlayerStatus
            {
                Number = player,
                IsConnected = remote != null && !IsSilent(remote),
                PingMilliseconds = remote?.PingMilliseconds ?? 0
            };
        }).ToArray();
    }

    public bool IsEveryoneConnected => Snapshot().All(player => player.IsConnected);

    private static bool IsSilent(Remote remote) => Environment.TickCount64 - Interlocked.Read(ref remote.LastHeardTicks) > SilenceLimit.TotalMilliseconds;

    internal IPAddress AddressOf(int player) => new(new[] { range[0], range[1], range[2], (byte)player });

    internal static Socket OpenSocket(IPEndPoint endPoint)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        try
        {
            socket.ReceiveBufferSize = 1 << 20;
            socket.SendBufferSize = 1 << 20;

            // Windows otherwise fails the next receive when an earlier datagram found nobody listening.
            if (OperatingSystem.IsWindows())
            {
                socket.IOControl(unchecked((int)0x9800000C), new byte[4], null);
            }

            socket.Bind(endPoint);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private Socket OpenGameSocket(int player, int port)
    {
        Socket socket = OpenSocket(new IPEndPoint(AddressOf(player), port));

        if (!gameSockets.TryAdd((player, port), socket))
        {
            socket.Dispose();
            return gameSockets[(player, port)];
        }

        _ = Task.Run(() => ReceiveFromGame(player, port, socket));
        return socket;
    }

    // ---- From the game here to the other players ----

    private async Task ReceiveFromGame(int player, int port, Socket socket)
    {
        byte[] buffer = new byte[MaxDatagramLength];
        IPAddress localAddress = AddressOf(LocalNumber);
        var anyone = new IPEndPoint(IPAddress.Any, 0);

        while (!stopping.IsCancellationRequested)
        {
            try
            {
                SocketReceiveFromResult result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, anyone, stopping.Token).ConfigureAwait(false);
                var from = (IPEndPoint)result.RemoteEndPoint;

                if (findsGame)
                {
                    // An emulator can take another port when it starts again.
                    if (!IPAddress.IsLoopback(from.Address))
                    {
                        continue;
                    }

                    if (!from.Equals(foundGame))
                    {
                        foundGame = from;
                        log($"the game here is at {from}.");
                    }

                    Interlocked.Increment(ref datagramsSent);
                    SendDatagram(player, port, port, buffer.AsSpan(0, result.ReceivedBytes));
                    continue;
                }

                // Only the game sends from this player's own address.
                if (!from.Address.Equals(localAddress))
                {
                    continue;
                }

                if (!localGamePorts.ContainsKey(from.Port) && localGamePorts.Count < MaxExtraPorts)
                {
                    localGamePorts[from.Port] = true;
                }

                Interlocked.Increment(ref datagramsSent);
                SendDatagram(player, from.Port, port, buffer.AsSpan(0, result.ReceivedBytes));
            }
            catch (Exception) when (stopping.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    // Data: kind, sender, receiver, sender's port, receiver's port, datagram id, piece, pieces, bytes.
    private void SendDatagram(int player, int fromPort, int toPort, ReadOnlySpan<byte> payload)
    {
        ushort id = (ushort)Interlocked.Increment(ref datagramCounter);
        int pieceCount = Math.Max(1, (payload.Length + MaxPieceLength - 1) / MaxPieceLength);
        Span<byte> message = stackalloc byte[DataHeaderLength + MaxPieceLength];

        for (int piece = 0; piece < pieceCount; piece++)
        {
            ReadOnlySpan<byte> bytes = payload.Slice(piece * MaxPieceLength, Math.Min(MaxPieceLength, payload.Length - (piece * MaxPieceLength)));
            message[0] = (byte)Kind.Data;
            message[1] = (byte)LocalNumber;
            message[2] = (byte)player;
            BinaryPrimitives.WriteUInt16LittleEndian(message[3..], (ushort)fromPort);
            BinaryPrimitives.WriteUInt16LittleEndian(message[5..], (ushort)toPort);
            BinaryPrimitives.WriteUInt16LittleEndian(message[7..], id);
            message[9] = (byte)piece;
            message[10] = (byte)pieceCount;
            bytes.CopyTo(message[DataHeaderLength..]);
            SendTowards(player, message[..(DataHeaderLength + bytes.Length)]);
        }
    }

    internal void SendStream(int player, ReadOnlySpan<byte> message) => SendTowards(player, message);

    private void SendTowards(int player, ReadOnlySpan<byte> message)
    {
        if (!IsHost)
        {
            SendSealed(hostEndPoint, message);
        }
        else if (remotes.TryGetValue(player, out Remote remote))
        {
            SendSealed(remote.EndPoint, message);
        }
    }

    private void SendSealed(IPEndPoint endPoint, ReadOnlySpan<byte> message)
    {
        Span<byte> packet = stackalloc byte[NonceLength + TagLength + message.Length];
        Span<byte> nonce = packet[..NonceLength];
        noncePrefix.CopyTo(nonce);
        BinaryPrimitives.WriteInt64LittleEndian(nonce[4..], Interlocked.Increment(ref nonceCounter));

        try
        {
            using var cipher = new AesGcm(key, TagLength);
            cipher.Encrypt(nonce, message, packet[(NonceLength + TagLength)..], packet.Slice(NonceLength, TagLength));
            outside.SendTo(packet, SocketFlags.None, endPoint);
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
        }
    }

    // ---- From the other players to the game here ----

    private async Task ReceiveFromOutside()
    {
        byte[] packet = new byte[MaxDatagramLength];
        byte[] message = new byte[MaxDatagramLength];
        var anyone = new IPEndPoint(IPAddress.Any, 0);
        using var cipher = new AesGcm(key, TagLength);

        while (!stopping.IsCancellationRequested)
        {
            try
            {
                SocketReceiveFromResult result = await outside.ReceiveFromAsync(packet, SocketFlags.None, anyone, stopping.Token).ConfigureAwait(false);
                int length = result.ReceivedBytes - NonceLength - TagLength;

                if (length < 1)
                {
                    continue;
                }

                cipher.Decrypt(packet.AsSpan(0, NonceLength), packet.AsSpan(NonceLength + TagLength, length), packet.AsSpan(NonceLength, TagLength), message.AsSpan(0, length));
                Take((IPEndPoint)result.RemoteEndPoint, message.AsSpan(0, length));
            }
            catch (Exception) when (stopping.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is CryptographicException or SocketException)
            {
                // Someone without the key, or a datagram that got damaged.
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    private void Take(IPEndPoint from, ReadOnlySpan<byte> message)
    {
        var kind = (Kind)message[0];

        if (message.Length < 2)
        {
            return;
        }

        int sender = message[1];

        switch (kind)
        {
            // Hello: kind, sender, the sender's clock. The answer carries that clock back.
            case Kind.Hello when IsHost && message.Length == 10 && otherPlayers.Contains(sender):
            {
                Remote remote = Hear(sender, from);
                Span<byte> welcome = stackalloc byte[18];
                welcome[0] = (byte)Kind.Welcome;
                welcome[1] = (byte)LocalNumber;
                message.Slice(2, 8).CopyTo(welcome[2..]);
                BinaryPrimitives.WriteInt64LittleEndian(welcome[10..], System.Diagnostics.Stopwatch.GetTimestamp());
                SendSealed(remote.EndPoint, welcome);
                return;
            }

            // Welcome: kind, sender, the receiver's own clock, the sender's clock. A guest gives the
            // host its clock back with a welcome of its own, so both sides know the ping.
            case Kind.Welcome when message.Length == 18 && (IsHost ? otherPlayers.Contains(sender) : sender == HostNumber):
            {
                Remote remote = Hear(sender, from);
                long sentAt = BinaryPrimitives.ReadInt64LittleEndian(message[2..]);

                if (sentAt != 0)
                {
                    remote.PingMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(sentAt).TotalMilliseconds;
                }

                if (!IsHost)
                {
                    Span<byte> answer = stackalloc byte[18];
                    answer[0] = (byte)Kind.Welcome;
                    answer[1] = (byte)LocalNumber;
                    message.Slice(10, 8).CopyTo(answer[2..]);
                    answer[10..].Clear();
                    SendSealed(hostEndPoint, answer);
                }

                return;
            }

            case Kind.Bye:
                if (IsHost ? remotes.ContainsKey(sender) : sender == HostNumber)
                {
                    remotes.TryRemove(sender, out _);
                    log($"player {sender} left.");
                    PlayerLeft?.Invoke(sender);
                }

                return;

            case Kind.Data when message.Length >= DataHeaderLength:
                TakeData(from, sender, message);
                return;

            case Kind.Stream when message.Length >= 3 && message[2] == LocalNumber && remotes.TryGetValue(sender, out Remote remote) && remote.EndPoint.Equals(from):
                StreamReceived?.Invoke(sender, message.ToArray());
                return;
        }
    }

    private Remote Hear(int player, IPEndPoint from)
    {
        if (!remotes.TryGetValue(player, out Remote remote))
        {
            remote = new Remote();
            remotes[player] = remote;
            log($"player {player} is connected.");
        }

        remote.EndPoint = from;
        Interlocked.Exchange(ref remote.LastHeardTicks, Environment.TickCount64);
        return remote;
    }

    private void TakeData(IPEndPoint from, int sender, ReadOnlySpan<byte> message)
    {
        int receiver = message[2];

        // The host takes a player's data only from where that player said hello.
        if (IsHost && !(remotes.TryGetValue(sender, out Remote remote) && remote.EndPoint.Equals(from)))
        {
            return;
        }

        if (receiver != LocalNumber)
        {
            if (IsHost && receiver != sender && remotes.TryGetValue(receiver, out Remote next))
            {
                SendSealed(next.EndPoint, message);
            }

            return;
        }

        if (!otherPlayers.Contains(sender))
        {
            return;
        }

        int fromPort = BinaryPrimitives.ReadUInt16LittleEndian(message[3..]);
        int toPort = BinaryPrimitives.ReadUInt16LittleEndian(message[5..]);
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(message[7..]);
        int piece = message[9];
        int pieceCount = message[10];
        ReadOnlySpan<byte> bytes = message[DataHeaderLength..];

        // Another player reaches the game's ports here and nothing else on this PC.
        if (!localGamePorts.ContainsKey(toPort) || piece >= pieceCount)
        {
            return;
        }

        if (pieceCount == 1)
        {
            GiveToGame(sender, fromPort, toPort, bytes);
            return;
        }

        byte[] whole = PutTogether(sender, id, piece, pieceCount, bytes);

        if (whole != null)
        {
            GiveToGame(sender, fromPort, toPort, whole);
        }
    }

    // Only the receiving loop comes here, so the table needs no lock.
    private byte[] PutTogether(int sender, ushort id, int piece, int pieceCount, ReadOnlySpan<byte> bytes)
    {
        if (!unfinished.TryGetValue((sender, id), out UnfinishedDatagram datagram) || datagram.Pieces.Length != pieceCount)
        {
            if (unfinished.Count >= MaxUnfinishedDatagrams)
            {
                unfinished.Remove(unfinished.MinBy(entry => entry.Value.StartedTicks).Key);
            }

            datagram = new UnfinishedDatagram { Pieces = new byte[pieceCount][], Missing = pieceCount, StartedTicks = Environment.TickCount64 };
            unfinished[(sender, id)] = datagram;
        }

        if (datagram.Pieces[piece] != null)
        {
            return null;
        }

        datagram.Pieces[piece] = bytes.ToArray();

        if (--datagram.Missing > 0)
        {
            return null;
        }

        unfinished.Remove((sender, id));
        return datagram.Pieces.SelectMany(part => part).ToArray();
    }

    private void GiveToGame(int sender, int fromPort, int toPort, ReadOnlySpan<byte> bytes)
    {
        try
        {
            if (!gameSockets.TryGetValue((sender, fromPort), out Socket socket))
            {
                if (fromPort == 0 || gameSockets.Count(entry => entry.Key.Player == sender) >= MaxExtraPorts)
                {
                    return;
                }

                socket = OpenGameSocket(sender, fromPort);
            }

            IPEndPoint game = findsGame ? foundGame : new IPEndPoint(AddressOf(LocalNumber), toPort);

            // It hasn't sent anything yet.
            if (game == null)
            {
                return;
            }

            socket.SendTo(bytes, SocketFlags.None, game);
            Interlocked.Increment(ref datagramsReceived);
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
        }
    }

    // ---- Staying connected ----

    private async Task KeepAlive()
    {
        byte[] hello = new byte[10];
        hello[0] = (byte)Kind.Hello;
        hello[1] = (byte)LocalNumber;

        while (!stopping.IsCancellationRequested)
        {
            // The guests' hellos also keep the way through their routers open.
            if (!IsHost)
            {
                BinaryPrimitives.WriteInt64LittleEndian(hello.AsSpan(2), System.Diagnostics.Stopwatch.GetTimestamp());
                SendSealed(hostEndPoint, hello);
            }

            foreach (var entry in remotes)
            {
                if (IsSilent(entry.Value) && remotes.TryRemove(entry))
                {
                    log($"player {entry.Key} is no longer answering.");
                    PlayerLeft?.Invoke(entry.Key);
                }
            }

            try
            {
                await Task.Delay(HelloInterval, stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0)
        {
            return;
        }

        if (outside != null)
        {
            Span<byte> bye = stackalloc byte[] { (byte)Kind.Bye, (byte)LocalNumber };

            if (IsHost)
            {
                foreach (Remote remote in remotes.Values)
                {
                    SendSealed(remote.EndPoint, bye);
                }
            }
            else
            {
                SendSealed(hostEndPoint, bye);
            }
        }

        stopping.Cancel();
        outside?.Dispose();

        foreach (Socket socket in gameSockets.Values)
        {
            socket.Dispose();
        }
    }
}
