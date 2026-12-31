// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A TCP proxy to the test server that passes on only the first bytes of what the server sends and then nothing more, so
/// a large value stops arriving partway through. The client's side keeps flowing.
/// </summary>
internal sealed class StallingSqlProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly TcpClient _server = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _running;
    private TcpClient? _client;
    private long _received;

    public StallingSqlProxy(string database, int bytesBeforeStall)
    {
        var settings = new SqlConnectionStringBuilder(database);
        string[] address = settings.DataSource.Replace("tcp:", string.Empty, StringComparison.OrdinalIgnoreCase).Split(',');
        int port = address.Length > 1 ? int.Parse(address[1], System.Globalization.CultureInfo.InvariantCulture) : 1433;
        _listener.Start();
        settings.DataSource = $"127.0.0.1,{((IPEndPoint)_listener.LocalEndpoint).Port}";
        settings.Pooling = false;
        settings.ConnectRetryCount = 0;
        ConnectionString = settings.ConnectionString;
        _running = RunAsync(address[0], port, bytesBeforeStall);
    }

    /// <summary>The database's connection string through this proxy, for one unpooled connection.</summary>
    public string ConnectionString { get; }

    /// <summary>The bytes that the server sent and the proxy passed on.</summary>
    public long Received => Interlocked.Read(ref _received);

    /// <summary>Completes when the proxy has stopped passing on what the server sends.</summary>
    public Task Stalled => _stalled.Task;

    /// <summary>Drops the client's connection.</summary>
    public void Disconnect() => _client!.Client.Close(0);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Dispose();
        _server.Dispose();
        _client?.Dispose();
        try
        {
            await _running;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // Closing the sockets ends the copies.
        }

        _stop.Dispose();
    }

    private async Task RunAsync(string host, int port, int bytesBeforeStall)
    {
        _client = await _listener.AcceptTcpClientAsync(_stop.Token);
        await _server.ConnectAsync(host, port, _stop.Token);
        NetworkStream client = _client.GetStream();
        NetworkStream server = _server.GetStream();
        await Task.WhenAll(client.CopyToAsync(server, _stop.Token), ForwardAsync(server, client, bytesBeforeStall));
    }

    private async Task ForwardAsync(NetworkStream server, NetworkStream client, int remaining)
    {
        byte[] buffer = new byte[4096];
        while (remaining > 0)
        {
            int read = await server.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), _stop.Token);
            if (read == 0)
            {
                return;
            }

            await client.WriteAsync(buffer.AsMemory(0, read), _stop.Token);
            Interlocked.Add(ref _received, read);
            remaining -= read;
        }

        _stalled.SetResult();
    }
}
