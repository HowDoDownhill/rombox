using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

// Carries TCP connections from the guests' games to a server that runs with the host's game, through
// a LanTunnel. PPSSPP needs it: the host's copy runs the ad hoc server and relays the players' packets.
//
// A guest's game connects to the host's address on its own PC. The host's GillCube connects to the
// server from that guest's address, so the server sees every player apart. An emulator's server is at
// 127.0.0.1. A port hosts at the host's own address in the tunnel.
//
// The tunnel loses and reorders datagrams like the internet does. Each piece of a connection has a
// number, the other side says which ones it has, and the missing ones are sent again.
public sealed class LanStreams : IDisposable
{
    // The message: kind, sender, receiver, connection, port, flags, number, next one wanted, and one bit
    // for each of the 32 after that which are already here.
    private const int HeaderLength = 20;
    private const int MaxPieceLength = 1200;
    private const int MaxPiecesOnTheWay = 64;
    private const int MaxPiecesForGame = 1024;

    // While a game sends little, a piece without a quick answer goes out a second time right away. Waiting
    // to be sure that it got lost would hold up everything after it.
    private const int SmallPieceLength = 400;
    private const int FewPieces = 12;
    private const double SpareAfterMilliseconds = 8;
    private const int MaxLinesPerPlayer = 64;

    private static readonly TimeSpan ServerWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan GiveUp = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(5);

    [Flags]
    private enum Flag : byte { None = 0, Piece = 1, Open = 2, End = 4 }

    private class Piece
    {
        public byte[] Message;
        public long SentAt;
        public long FirstSentAt;
        public int Tries;
        public bool HasSpare;
    }

    private class Line
    {
        public int Player;
        public ushort Id;
        public int Port;
        public Socket Game;
        public readonly CancellationTokenSource Closing = new();
        public readonly SortedDictionary<uint, Piece> OnTheWay = new();
        public readonly SemaphoreSlim Room = new(MaxPiecesOnTheWay);
        public uint NextNumber;
        public readonly Dictionary<uint, (Flag Flags, byte[] Bytes)> Early = new();
        public readonly Channel<byte[]> ForGame = Channel.CreateUnbounded<byte[]>();
        public int PiecesForGame;
        public uint Wanted;
        public bool HasEndedHere;
        public bool HasEndedThere;
        public long DoneAt;
        public double RoundTrip = 100;
        public double Variation = 50;

        public double ResendAfter => Math.Clamp(RoundTrip + (4 * Variation), 30, 1000);
    }

    private readonly LanTunnel tunnel;
    private readonly int[] ports;
    private readonly Action<string> log;
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<(int Player, ushort Id), Line> lines = new();
    private readonly List<Socket> listeners = new();
    private readonly IPAddress serverAddress;
    private int lastId = Random.Shared.Next(ushort.MaxValue);
    private int isDisposed;

    public int OpenLines => lines.Count;

    public LanStreams(LanTunnel tunnel, IEnumerable<int> ports, Action<string> log = null, bool gameIsServer = false)
    {
        this.tunnel = tunnel;
        serverAddress = gameIsServer ? tunnel.AddressOf(LanTunnel.HostNumber) : IPAddress.Loopback;
        this.ports = ports.Distinct().ToArray();
        this.log = log ?? (_ => { });

        try
        {
            foreach (int port in tunnel.IsHost ? Array.Empty<int>() : this.ports)
            {
                var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                listeners.Add(listener);
                listener.Bind(new IPEndPoint(tunnel.AddressOf(LanTunnel.HostNumber), port));
                listener.Listen();
                _ = Task.Run(() => TakeConnections(listener, port));
            }
        }
        catch
        {
            Dispose();
            throw;
        }

        tunnel.StreamReceived = Take;
        tunnel.PlayerLeft = CloseLinesOf;
        _ = Task.Run(SendAgain);
    }

    // ---- Opening ----

    private async Task TakeConnections(Socket listener, int port)
    {
        while (!stopping.IsCancellationRequested)
        {
            Socket game;

            try
            {
                game = await listener.AcceptAsync(stopping.Token).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                continue;
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }

            if (lines.Count >= MaxLinesPerPlayer)
            {
                game.Dispose();
                continue;
            }

            game.NoDelay = true;
            var line = new Line { Player = LanTunnel.HostNumber, Id = (ushort)Interlocked.Increment(ref lastId), Port = port, Game = game };
            lines[(line.Player, line.Id)] = line;
            Send(line, Flag.Open, ReadOnlySpan<byte>.Empty);
            StartCarrying(line);
        }
    }

    // The game with the server can still be starting.
    private async Task ConnectToServer(Line line)
    {
        long startedAt = Stopwatch.GetTimestamp();

        while (!line.Closing.IsCancellationRequested)
        {
            var game = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

            try
            {
                game.Bind(new IPEndPoint(tunnel.AddressOf(line.Player), 0));
                await game.ConnectAsync(new IPEndPoint(serverAddress, line.Port), line.Closing.Token).ConfigureAwait(false);
                line.Game = game;

                // The line was closed in between, and nobody else would close this.
                if (line.Closing.IsCancellationRequested)
                {
                    game.Dispose();
                    return;
                }

                StartCarrying(line);
                return;
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException or ObjectDisposedException)
            {
                game.Dispose();
            }

            if (Stopwatch.GetElapsedTime(startedAt) > ServerWait)
            {
                log($"nothing answers on port {line.Port} here.");
                End(line);
                return;
            }

            await Task.Delay(200).ConfigureAwait(false);
        }
    }

    private void StartCarrying(Line line)
    {
        _ = Task.Run(() => ReadFromGame(line));
        _ = Task.Run(() => WriteToGame(line));
    }

    // ---- From the game here ----

    private async Task ReadFromGame(Line line)
    {
        byte[] buffer = new byte[MaxPieceLength - HeaderLength];

        try
        {
            while (true)
            {
                await line.Room.WaitAsync(line.Closing.Token).ConfigureAwait(false);
                int length = await line.Game.ReceiveAsync(buffer, SocketFlags.None, line.Closing.Token).ConfigureAwait(false);

                if (length == 0)
                {
                    break;
                }

                Send(line, Flag.None, buffer.AsSpan(0, length));
            }
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or ObjectDisposedException)
        {
        }

        End(line);
    }

    private void End(Line line)
    {
        lock (line)
        {
            if (line.HasEndedHere)
            {
                return;
            }

            line.HasEndedHere = true;
        }

        Send(line, Flag.End, ReadOnlySpan<byte>.Empty);
    }

    private void Send(Line line, Flag flags, ReadOnlySpan<byte> bytes)
    {
        lock (line)
        {
            byte[] message = new byte[HeaderLength + bytes.Length];
            bytes.CopyTo(message.AsSpan(HeaderLength));
            uint number = line.NextNumber++;
            WriteHeader(line, message, flags | Flag.Piece, number);
            long now = Stopwatch.GetTimestamp();
            line.OnTheWay[number] = new Piece { Message = message, SentAt = now, FirstSentAt = now, Tries = 1 };
            tunnel.SendStream(line.Player, message);
        }
    }

    private void WriteHeader(Line line, Span<byte> message, Flag flags, uint number)
    {
        message[0] = LanTunnel.StreamKind;
        message[1] = (byte)tunnel.LocalNumber;
        message[2] = (byte)line.Player;
        message[3] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(message[4..], line.Id);
        BinaryPrimitives.WriteUInt16LittleEndian(message[6..], (ushort)line.Port);
        BinaryPrimitives.WriteUInt32LittleEndian(message[8..], number);
        message[3] = (byte)flags;
        WriteWanted(line, message);
    }

    private static void WriteWanted(Line line, Span<byte> message)
    {
        uint alreadyHere = 0;

        for (int bit = 0; bit < 32 && line.Early.Count > 0; bit++)
        {
            if (line.Early.ContainsKey(line.Wanted + 1 + (uint)bit))
            {
                alreadyHere |= 1u << bit;
            }
        }

        BinaryPrimitives.WriteUInt32LittleEndian(message[12..], line.Wanted);
        BinaryPrimitives.WriteUInt32LittleEndian(message[16..], alreadyHere);
    }

    // ---- From the other side ----

    private void Take(int sender, byte[] message)
    {
        if (message.Length < HeaderLength || (!tunnel.IsHost && sender != LanTunnel.HostNumber))
        {
            return;
        }

        var flags = (Flag)message[3];
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(4));
        int port = BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(6));

        if (!lines.TryGetValue((sender, id), out Line line))
        {
            // A guest reaches the server's ports and nothing else on this PC.
            if (!tunnel.IsHost || !flags.HasFlag(Flag.Open) || !ports.Contains(port) || lines.Keys.Count(key => key.Player == sender) >= MaxLinesPerPlayer)
            {
                return;
            }

            line = new Line { Player = sender, Id = id, Port = port };
            lines[(sender, id)] = line;
            _ = Task.Run(() => ConnectToServer(line));
        }

        lock (line)
        {
            TakeWanted(line, BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(12)), BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(16)));

            if (flags.HasFlag(Flag.Piece))
            {
                TakePiece(line, flags, BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(8)), message);

                Span<byte> answer = stackalloc byte[HeaderLength];
                WriteHeader(line, answer, Flag.None, 0);
                tunnel.SendStream(line.Player, answer);
            }

            if (line.DoneAt == 0 && line.HasEndedHere && line.HasEndedThere && line.OnTheWay.Count == 0)
            {
                line.DoneAt = Stopwatch.GetTimestamp();
            }
        }
    }

    private void TakePiece(Line line, Flag flags, uint number, byte[] message)
    {
        // The number can wrap around, so only the distance counts.
        int ahead = (int)(number - line.Wanted);

        // Without room it stays unanswered, and the other side sends it again.
        if (ahead < 0 || ahead > MaxPiecesOnTheWay || Volatile.Read(ref line.PiecesForGame) > MaxPiecesForGame)
        {
            return;
        }

        line.Early.TryAdd(number, (flags, message[HeaderLength..]));

        while (line.Early.Remove(line.Wanted, out var piece))
        {
            line.Wanted++;

            if (piece.Bytes.Length > 0)
            {
                Interlocked.Increment(ref line.PiecesForGame);
                line.ForGame.Writer.TryWrite(piece.Bytes);
            }

            if (piece.Flags.HasFlag(Flag.End))
            {
                line.HasEndedThere = true;
                line.ForGame.Writer.TryComplete();
            }
        }
    }

    private void TakeWanted(Line line, uint wanted, uint alreadyThere)
    {
        if (line.OnTheWay.Count == 0)
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();
        uint newest = wanted;

        for (int bit = 0; bit < 32; bit++)
        {
            if ((alreadyThere & (1u << bit)) != 0)
            {
                newest = wanted + 1 + (uint)bit;
            }
        }

        foreach (uint number in line.OnTheWay.Keys.ToArray())
        {
            int ahead = (int)(number - wanted);
            bool isThere = ahead < 0 || (ahead is > 0 and <= 32 && (alreadyThere & (1u << (ahead - 1))) != 0);
            Piece piece = line.OnTheWay[number];

            if (isThere)
            {
                line.OnTheWay.Remove(number);

                if (piece.Tries == 1)
                {
                    double roundTrip = Stopwatch.GetElapsedTime(piece.SentAt, now).TotalMilliseconds;
                    line.Variation += (Math.Abs(roundTrip - line.RoundTrip) - line.Variation) / 4;
                    line.RoundTrip += (roundTrip - line.RoundTrip) / 8;
                }

                try
                {
                    line.Room.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
            else if (piece.Tries == 1 && (int)(newest - number) >= 2)
            {
                // Two later ones got there, so this one was lost.
                Resend(line, piece, now);
            }
        }
    }

    private async Task WriteToGame(Line line)
    {
        try
        {
            await foreach (byte[] bytes in line.ForGame.Reader.ReadAllAsync(line.Closing.Token).ConfigureAwait(false))
            {
                Interlocked.Decrement(ref line.PiecesForGame);

                for (int sent = 0; sent < bytes.Length;)
                {
                    sent += await line.Game.SendAsync(bytes.AsMemory(sent), SocketFlags.None, line.Closing.Token).ConfigureAwait(false);
                }
            }

            line.Game.Shutdown(SocketShutdown.Send);
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The game closed its side. What still arrives has nowhere to go.
            line.Game.Dispose();
            Volatile.Write(ref line.PiecesForGame, int.MinValue / 2);
            End(line);
        }
    }

    // ---- What got lost ----

    private void Resend(Line line, Piece piece, long now)
    {
        piece.SentAt = now;
        piece.Tries++;
        WriteWanted(line, piece.Message);
        tunnel.SendStream(line.Player, piece.Message);
    }

    private async Task SendAgain()
    {
        while (!stopping.IsCancellationRequested)
        {
            foreach (Line line in lines.Values)
            {
                bool isOver;

                lock (line)
                {
                    long now = Stopwatch.GetTimestamp();
                    isOver = line.DoneAt != 0 && Stopwatch.GetElapsedTime(line.DoneAt, now) > Linger;

                    foreach (Piece piece in line.OnTheWay.Values)
                    {
                        if (Stopwatch.GetElapsedTime(piece.FirstSentAt, now) > GiveUp)
                        {
                            log($"a connection on port {line.Port} got no answer and is closed.");
                            isOver = true;
                            break;
                        }

                        if (Stopwatch.GetElapsedTime(piece.SentAt, now).TotalMilliseconds > line.ResendAfter * Math.Min(piece.Tries, 4))
                        {
                            Resend(line, piece, now);
                        }
                        else if (!piece.HasSpare && piece.Message.Length <= SmallPieceLength && line.OnTheWay.Count <= FewPieces && Stopwatch.GetElapsedTime(piece.SentAt, now).TotalMilliseconds > SpareAfterMilliseconds)
                        {
                            piece.HasSpare = true;
                            tunnel.SendStream(line.Player, piece.Message);
                        }
                    }
                }

                if (isOver)
                {
                    Close(line);
                }
            }

            try
            {
                await Task.Delay(10, stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    // ---- Closing ----

    private void Close(Line line)
    {
        lines.TryRemove((line.Player, line.Id), out _);
        line.Closing.Cancel();
        line.Game?.Dispose();
    }

    private void CloseLinesOf(int player)
    {
        foreach (Line line in lines.Values.Where(line => line.Player == player).ToArray())
        {
            Close(line);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0)
        {
            return;
        }

        tunnel.StreamReceived = null;
        tunnel.PlayerLeft = null;
        stopping.Cancel();

        foreach (Socket listener in listeners)
        {
            listener.Dispose();
        }

        foreach (Line line in lines.Values)
        {
            Close(line);
        }
    }
}
