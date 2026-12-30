// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// Body reads over a real <see cref="SocketsHttpHandler"/> connection (HTTP/1.1), whose content neither blocks a thread
/// while it waits nor makes its disposal wait for a pending read. The client's promise to end a stalled read rests on that.
/// </summary>
public sealed class SocketTransportTests
{
    private const string ContentLength = "Content-Length: 100\r\n\r\n[ ";
    private const string Chunked = "Transfer-Encoding: chunked\r\n\r\n2\r\n[ \r\n";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(ContentLength, true)]
    [InlineData(ContentLength, false)]
    [InlineData(Chunked, true)]
    [InlineData(Chunked, false)]
    public async Task GivenABodyThatStalls_WhenTheCallerCancelsOrHttpClientTimesOut_ThenTheCallEnds(string framingAndStart, bool cancel)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = cancel ? Patience * 2 : TimeSpan.FromSeconds(1) };
        var client = new OpenEhrClient(http, OpenEhrServiceAddress.SingleTenant(Root(listener)));
        using var cts = new CancellationTokenSource();

        Task call = client.ListTemplatesAsync(cts.Token);
        using TcpClient connection = await StallAsync(listener, framingAndStart);
        if (cancel)
        {
            await Task.Delay(200); // lets the client reach the body; cancelling earlier passes too
            await cts.CancelAsync();
        }

        Exception? exception = await Record.ExceptionAsync(() => call.WaitAsync(Patience));

        OperationCanceledException ended = exception.ShouldBeAssignableTo<OperationCanceledException>()!;
        (ended.InnerException is TimeoutException).ShouldBe(!cancel);
    }

    [Theory]
    [InlineData(ContentLength)]
    [InlineData(Chunked)]
    public async Task GivenAStalledReadWithoutAToken_WhenTheResponseIsDisposed_ThenNeitherTheReadNorTheDisposalBlocks(string framingAndStart)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });

        Task<HttpResponseMessage> send = http.GetAsync(Root(listener), HttpCompletionOption.ResponseHeadersRead);
        using TcpClient connection = await StallAsync(listener, framingAndStart);
        HttpResponseMessage response = await send.WaitAsync(Patience);
        Task copy = Task.CompletedTask;
        await Task.Run(() => { copy = response.Content.CopyToAsync(Stream.Null); }).WaitAsync(Patience);

        copy.IsCompleted.ShouldBeFalse();
        await Task.Run(response.Dispose).WaitAsync(Patience);
        (await Record.ExceptionAsync(() => copy.WaitAsync(Patience))).ShouldNotBeNull().ShouldNotBeOfType<TimeoutException>();
    }

    private static Uri Root(TcpListener listener) => new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");

    /// <summary>Answers one request with the headers and the start of a body, and then nothing more.</summary>
    private static async Task<TcpClient> StallAsync(TcpListener listener, string framingAndStart)
    {
        TcpClient connection = await listener.AcceptTcpClientAsync().WaitAsync(Patience);
        NetworkStream stream = connection.GetStream();
        await stream.ReadAtLeastAsync(new byte[4096], 1).AsTask().WaitAsync(Patience);
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n" + framingAndStart));
        return connection;
    }
}
