// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// A loopback server on an ephemeral port that answers every HTTP request with one fixed status. By default the body is
/// empty; with <c>stallBody</c> it promises a body in <c>Content-Length</c> and never sends it.
/// </summary>
internal sealed class StubHttpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly byte[] _response;
    private readonly bool _stallBody;
    private readonly Task _serving;

    public StubHttpServer(HttpStatusCode status, bool stallBody = false)
    {
        _stallBody = stallBody;
        _response = Encoding.ASCII.GetBytes($"HTTP/1.1 {(int)status} {status}\r\nContent-Length: {(stallBody ? 1024 : 0)}\r\nConnection: close\r\n\r\n");
        _listener.Start();
        Root = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");
        _serving = ServeAsync();
    }

    public Uri Root { get; }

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

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                while (await reader.ReadLineAsync() is { Length: > 0 })
                {
                    // Skip the request line and headers up to the blank line.
                }

                await stream.WriteAsync(_response);
                if (_stallBody)
                {
                    await Task.Delay(Timeout.Infinite, _stop.Token);
                }
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException or InvalidOperationException or IOException or OperationCanceledException)
        {
            // The server was disposed (or the probe hung up): nothing more to serve.
        }
    }
}
