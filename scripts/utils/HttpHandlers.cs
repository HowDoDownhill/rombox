using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

// Counts one handler's requests and the bytes that cross the network for them, in both
// directions, headers included.
public sealed class TransferCounter
{
    private long requests;
    private long bytesReceived;
    private long bytesSent;

    public long Requests => Interlocked.Read(ref requests);

    public long BytesReceived => Interlocked.Read(ref bytesReceived);

    public long BytesSent => Interlocked.Read(ref bytesSent);

    public void AddRequest()
    {
        Interlocked.Increment(ref requests);
    }

    public void AddReceived(int count)
    {
        Interlocked.Add(ref bytesReceived, count);
    }

    public void AddSent(int count)
    {
        Interlocked.Add(ref bytesSent, count);
    }
}

public static class HttpHandlers
{
    // For file transfers. The body arrives as the server stores it, so Content-Length is the size
    // of the file and download progress can trust it.
    public static SocketsHttpHandler Create()
    {
        return new SocketsHttpHandler
        {
            ConnectCallback = ConnectAsync,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
    }

    // For requests that answer with text, such as RomM's API. The server may send the answer
    // compressed (gzip or brotli) and it is unpacked here, which leaves a compressed answer with no
    // Content-Length. A counter, when given, counts the requests and their bytes on the network.
    public static HttpMessageHandler CreateForApi(TransferCounter counter = null)
    {
        SocketsHttpHandler handler = Create();
        handler.AutomaticDecompression = DecompressionMethods.All;

        if (counter == null)
        {
            return handler;
        }

        handler.ConnectCallback = async (context, cancellationToken) =>
            new CountingStream(await ConnectAsync(context, cancellationToken), counter);

        return new RequestCounter(handler, counter);
    }

    private sealed class RequestCounter : DelegatingHandler
    {
        private readonly TransferCounter counter;

        public RequestCounter(HttpMessageHandler inner, TransferCounter counter) : base(inner)
        {
            this.counter = counter;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            counter.AddRequest();
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class CountingStream : Stream
    {
        private readonly Stream inner;
        private readonly TransferCounter counter;

        public CountingStream(Stream inner, TransferCounter counter)
        {
            this.inner = inner;
            this.counter = counter;
        }

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            counter.AddReceived(read);
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            counter.AddReceived(read);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            counter.AddSent(count);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            counter.AddSent(buffer.Length);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        string host = context.DnsEndPoint.Host;
        int port = context.DnsEndPoint.Port;

        if (IPAddress.TryParse(host, out IPAddress literalAddress))
        {
            return await ConnectToFirstReachableAsync(new[] { literalAddress }, port, cancellationToken)
                ?? throw new SocketException((int)SocketError.HostUnreachable);
        }

        var pendingLookups = new List<Task<IPAddress[]>>
        {
            Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, cancellationToken),
            Dns.GetHostAddressesAsync(host, AddressFamily.InterNetworkV6, cancellationToken)
        };

        foreach (Task<IPAddress[]> lookup in pendingLookups)
        {
            _ = lookup.ContinueWith(faulted => _ = faulted.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }

        Exception lastFailure = null;
        bool anyAddressFound = false;

        while (pendingLookups.Count > 0)
        {
            Task<IPAddress[]> finishedLookup = await Task.WhenAny(pendingLookups);
            pendingLookups.Remove(finishedLookup);

            if (!finishedLookup.IsCompletedSuccessfully || finishedLookup.Result.Length == 0)
            {
                continue;
            }

            anyAddressFound = true;

            try
            {
                Stream connection = await ConnectToFirstReachableAsync(finishedLookup.Result, port, cancellationToken);

                if (connection != null)
                {
                    return connection;
                }
            }

            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                lastFailure = failure;
            }
        }

        if (!anyAddressFound)
        {
            Stream fallbackConnection = await ConnectToFirstReachableAsync(await Dns.GetHostAddressesAsync(host, cancellationToken), port, cancellationToken);

            if (fallbackConnection != null)
            {
                return fallbackConnection;
            }
        }

        throw lastFailure ?? new SocketException((int)SocketError.HostUnreachable);
    }

    private static async Task<Stream> ConnectToFirstReachableAsync(IPAddress[] addresses, int port, CancellationToken cancellationToken)
    {
        Exception lastFailure = null;

        foreach (IPAddress address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }

            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                socket.Dispose();
                lastFailure = failure;
            }
        }

        if (lastFailure != null)
        {
            throw lastFailure;
        }

        return null;
    }
}
