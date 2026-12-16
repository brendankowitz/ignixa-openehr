// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// A loopback server on an ephemeral port that misbehaves on purpose in one fixed way, for every connection it
/// accepts: a plain status answer, a redirect, raw bytes that are not HTTP, a close right after the request, or silence.
/// </summary>
internal sealed class StubHttpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<NetworkStream, CancellationToken, Task> _handle;
    private readonly Task _serving;

    /// <summary>Answers every request with <paramref name="status"/>; with <paramref name="stallBody"/> it promises a body and never sends it.</summary>
    public StubHttpServer(HttpStatusCode status, bool stallBody = false)
        : this(async (stream, stop) =>
        {
            await ReadRequestAsync(stream, stop);
            await WriteAsync(stream, $"HTTP/1.1 {(int)status} {status}\r\nContent-Length: {(stallBody ? 1024 : 0)}\r\nConnection: close\r\n\r\n", stop);
            if (stallBody)
            {
                await Task.Delay(Timeout.Infinite, stop);
            }
        })
    {
    }

    private StubHttpServer(Func<NetworkStream, CancellationToken, Task> handle)
    {
        _handle = handle;
        _listener.Start();
        Root = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");
        _serving = ServeAsync();
    }

    public Uri Root { get; }

    /// <summary>Answers every request with a 302 to <paramref name="location"/>.</summary>
    public static StubHttpServer Redirecting(Uri location) => new(async (stream, stop) =>
    {
        await ReadRequestAsync(stream, stop);
        await WriteAsync(stream, $"HTTP/1.1 302 Found\r\nLocation: {location.AbsoluteUri}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", stop);
    });

    /// <summary>Answers 200 to a request for exactly <paramref name="path"/> (no query) and 404 to any other.</summary>
    public static StubHttpServer AnsweringOkOnlyAt(string path) => new(async (stream, stop) =>
    {
        string requestLine = await ReadRequestAsync(stream, stop);
        bool matches = requestLine.Split(' ') is [_, string target, _] && target == path;
        await WriteAsync(stream, $"HTTP/1.1 {(matches ? "200 OK" : "404 Not Found")}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", stop);
    });

    /// <summary>Reads the first bytes sent, writes <paramref name="response"/> as is (it need not be HTTP) and closes.</summary>
    public static StubHttpServer SendingRaw(string response) => new(async (stream, stop) =>
    {
        await stream.ReadAtLeastAsync(new byte[4096], 1, throwOnEndOfStream: false, stop);
        await WriteAsync(stream, response, stop);
    });

    /// <summary>Reads the whole request, then closes the connection without sending a byte.</summary>
    public static StubHttpServer ClosingAfterRequest() => new((stream, stop) => ReadRequestAsync(stream, stop));

    /// <summary>Reads the whole request and then never answers.</summary>
    public static StubHttpServer Silent() => new(async (stream, stop) =>
    {
        await ReadRequestAsync(stream, stop);
        await Task.Delay(Timeout.Infinite, stop);
    });

    /// <summary>Reads the whole request, writes <paramref name="partialResponse"/> (a status line, say) and then never sends another byte.</summary>
    public static StubHttpServer SendingThenStalling(string partialResponse) => new(async (stream, stop) =>
    {
        await ReadRequestAsync(stream, stop);
        await WriteAsync(stream, partialResponse, stop);
        await Task.Delay(Timeout.Infinite, stop);
    });

    /// <summary>A loopback address that nothing listens on: the port was free a moment ago.</summary>
    public static Uri ClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
        _serving.GetAwaiter().GetResult();
        _stop.Dispose();
    }

    // Reads the request line and the headers up to the blank line, and returns the request line.
    private static async Task<string> ReadRequestAsync(NetworkStream stream, CancellationToken stop)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        string requestLine = await reader.ReadLineAsync(stop) ?? string.Empty;
        while (await reader.ReadLineAsync(stop) is { Length: > 0 })
        {
            // Skip the headers.
        }

        return requestLine;
    }

    private static Task WriteAsync(NetworkStream stream, string text, CancellationToken stop)
        => stream.WriteAsync(Encoding.ASCII.GetBytes(text), stop).AsTask();

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                try
                {
                    await _handle(client.GetStream(), _stop.Token);
                }
                catch (IOException)
                {
                    // The client hung up mid-exchange (for instance a TLS client rejecting our reply): serve the next one.
                }
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            // The server was disposed: nothing more to serve.
        }
    }
}
