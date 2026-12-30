// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// The client reads at most <see cref="HttpClient.MaxResponseContentBufferSize"/> bytes of any response body, after it
/// has the status and headers, and still honours <see cref="HttpClient.Timeout"/> and the caller's cancellation while
/// it reads.
/// </summary>
public sealed class ResponseBodyLimitTests
{
    private const int Limit = 1024;

    [Theory]
    [InlineData(Limit + 1)]
    [InlineData(1024 * 1024)]
    public async Task GivenSuccessBodyOfUnknownLengthOverLimit_WhenReading_ThenThrowsBodyTooLargeWithoutReadingFurther(long length)
    {
        var body = new GeneratedStream(length);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(Response(HttpStatusCode.OK, body)));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => Client(handler).ListTemplatesAsync());

        exception.Reason.ShouldBe(OpenEhrFailureReason.BodyTooLarge);
        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        exception.Message.ShouldBe("The openEHR server sent a body larger than the HttpClient's MaxResponseContentBufferSize in answer to the GET request with status 200 (OK).");
        exception.InnerException.ShouldBeNull();
        body.BytesRead.ShouldBe(Limit + 1);
    }

    [Fact]
    public async Task GivenErrorBodyOfUnknownLengthOverLimit_WhenReading_ThenThrowsBodyTooLargeWithActualStatusAndETag()
    {
        var body = new GeneratedStream(1024 * 1024, (byte)'{');
        var handler = new FakeHttpMessageHandler().RespondWith(_ =>
        {
            HttpResponseMessage response = Response(HttpStatusCode.PreconditionFailed, body);
            response.Headers.ETag = new EntityTagHeaderValue("\"current::node::2\"");
            return Task.FromResult(response);
        });

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => Client(handler).ListTemplatesAsync());

        exception.Reason.ShouldBe(OpenEhrFailureReason.BodyTooLarge);
        exception.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        exception.ETag.ShouldBe("current::node::2");
        exception.ServerMessage.ShouldBeNull();
        exception.Errors.ShouldBeEmpty();
        body.BytesRead.ShouldBe(Limit + 1);
    }

    [Fact]
    public async Task GivenDeclaredContentLengthOverLimit_WhenReading_ThenThrowsBodyTooLargeWithoutReadingTheBody()
    {
        var body = new GeneratedStream(Limit + 1);
        var handler = new FakeHttpMessageHandler().RespondWith(_ =>
        {
            HttpResponseMessage response = Response(HttpStatusCode.OK, body);
            response.Content.Headers.ContentLength = Limit + 1;
            return Task.FromResult(response);
        });

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => Client(handler).ListTemplatesAsync());

        exception.Reason.ShouldBe(OpenEhrFailureReason.BodyTooLarge);
        body.BytesRead.ShouldBe(0);
    }

    [Fact]
    public async Task GivenBodyOfUnknownLengthExactlyAtLimit_WhenReading_ThenSucceeds()
    {
        byte[] json = Encoding.UTF8.GetBytes("[" + new string(' ', Limit - 2) + "]");
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(Response(HttpStatusCode.OK, new MemoryStream(json))));

        OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>> response = await Client(handler).ListTemplatesAsync();

        response.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenBodyThatStallsPastHttpClientTimeout_WhenReading_ThenThrowsTimeoutAsHttpClientDoes()
    {
        var body = new GeneratedStream(0, hangAtEnd: true);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(Response(HttpStatusCode.OK, body)));
        var client = new OpenEhrClient(new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(200) }, OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")));

        Exception? exception = await Record.ExceptionAsync(() => client.ListTemplatesAsync().WaitAsync(TimeSpan.FromSeconds(10)));

        exception.ShouldBeOfType<TaskCanceledException>().InnerException.ShouldBeOfType<TimeoutException>();
        body.Hanging.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenCallerCancelsWhileBodyIsRead_WhenReading_ThenThrowsOperationCanceledForCallerToken()
    {
        using var cts = new CancellationTokenSource();
        var body = new GeneratedStream(0, hangAtEnd: true);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(Response(HttpStatusCode.OK, body)));

        Task<OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>>> call = Client(handler).ListTemplatesAsync(cts.Token);
        await body.Hanging.WaitAsync(TimeSpan.FromSeconds(10));
        await cts.CancelAsync();
        Exception? exception = await Record.ExceptionAsync(() => call.WaitAsync(TimeSpan.FromSeconds(10)));

        OperationCanceledException canceled = exception.ShouldBeAssignableTo<OperationCanceledException>()!;
        canceled.CancellationToken.ShouldBe(cts.Token);
        canceled.InnerException.ShouldNotBeOfType<TimeoutException>();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, HttpRequestError.ResponseEnded)]
    [InlineData(HttpStatusCode.Conflict, HttpRequestError.ResponseEnded)]
    [InlineData(HttpStatusCode.OK, null)]
    public async Task GivenConnectionFailsPartwayThroughBody_WhenReading_ThenThrowsHttpRequestExceptionAsHttpClientDoes(HttpStatusCode status, HttpRequestError? transportError)
    {
        IOException failure = transportError is { } error ? new HttpIOException(error, "secret body fragment") : new IOException("secret body fragment");
        var body = new GeneratedStream(100, (byte)'[', failAtEnd: failure);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(Response(status, body)));

        Exception? exception = await Record.ExceptionAsync(() => Client(handler).ListTemplatesAsync());

        HttpRequestException transport = exception.ShouldBeOfType<HttpRequestException>();
        transport.HttpRequestError.ShouldBe(transportError ?? HttpRequestError.Unknown);
        transport.Message.ShouldBe("The response body could not be read.");
        transport.InnerException.ShouldBeSameAs(failure);
        transport.StatusCode.ShouldBeNull();
        body.BytesRead.ShouldBe(100);
    }

    // A transport that already classified its failure, by an error or a status, keeps its own exception, whichever way the
    // body is read.
    [Theory]
    [InlineData(true, HttpRequestError.ConnectionError, null)]
    [InlineData(false, HttpRequestError.ConnectionError, null)]
    [InlineData(true, HttpRequestError.ResponseEnded, HttpStatusCode.BadGateway)]
    [InlineData(false, HttpRequestError.ResponseEnded, HttpStatusCode.BadGateway)]
    public async Task GivenTheBodyFailsWithAClassifiedHttpRequestException_WhenReading_ThenItPropagatesUnchanged(bool stream, HttpRequestError error, HttpStatusCode? status)
    {
        IOException inner = status is null ? new IOException("socket") : new HttpIOException(error, "socket");
        var failure = new HttpRequestException(error, "connection lost", inner, status);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(stream
            ? Response(HttpStatusCode.OK, new GeneratedStream(1, (byte)'[', failAtEnd: failure))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new GeneratedContent([(byte)'['], failAtEnd: failure) }));

        Exception? exception = await Record.ExceptionAsync(() => Client(handler).ListTemplatesAsync());

        exception.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task GivenBodyReadFailsBecauseCallerCancelled_WhenReading_ThenFailureIsNotReportedAsTransportError()
    {
        using var cts = new CancellationTokenSource();
        var failure = new IOException("aborted on cancellation");
        var body = new GeneratedStream(0, hangAtEnd: true, failAtEnd: failure);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(Response(HttpStatusCode.OK, body)));

        Task<OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>>> call = Client(handler).ListTemplatesAsync(cts.Token);
        await body.Hanging.WaitAsync(TimeSpan.FromSeconds(10));
        await cts.CancelAsync();
        Exception? exception = await Record.ExceptionAsync(() => call.WaitAsync(TimeSpan.FromSeconds(10)));

        exception.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task GivenContentWithoutAStreamOverLimit_WhenReading_ThenThrowsBodyTooLargeWithoutBufferingIt()
    {
        var content = new GeneratedContent([], length: 1024 * 1024);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => Client(handler).ListTemplatesAsync());

        exception.Reason.ShouldBe(OpenEhrFailureReason.BodyTooLarge);
        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        content.BytesWritten.ShouldBe(Limit);
    }

    [Fact]
    public async Task GivenStreamContentThatBuffersItsReadStreamOverLimit_WhenReading_ThenThrowsBodyTooLargeWithoutBufferingIt()
    {
        var body = new GeneratedStream(1024 * 1024);
        var content = new BufferingStreamContent(body);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => Client(handler).ListTemplatesAsync());

        exception.Reason.ShouldBe(OpenEhrFailureReason.BodyTooLarge);
        content.Buffered.ShouldBeFalse();
        body.BytesRead.ShouldBeLessThan(1024 * 1024);
    }

    [Fact]
    public async Task GivenContentWithoutAStreamExactlyAtLimit_WhenReading_ThenSucceeds()
    {
        byte[] json = Encoding.UTF8.GetBytes("[" + new string(' ', Limit - 2) + "]");
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new GeneratedContent(json) }));

        OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>> response = await Client(handler).ListTemplatesAsync();

        response.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenContentWithoutAStreamFailsPartwayThrough_WhenReading_ThenThrowsTheSameTransportFailureAsAStream()
    {
        var failure = new HttpIOException(HttpRequestError.ResponseEnded, "secret body fragment");
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new GeneratedContent([(byte)'['], failAtEnd: failure) }));

        Exception? exception = await Record.ExceptionAsync(() => Client(handler).ListTemplatesAsync());

        HttpRequestException transport = exception.ShouldBeOfType<HttpRequestException>();
        transport.HttpRequestError.ShouldBe(HttpRequestError.ResponseEnded);
        transport.Message.ShouldBe("The response body could not be read.");
        transport.InnerException.ShouldBeSameAs(failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenCallerCancelsABodyReadThatIgnoresItsToken_WhenReading_ThenTheReadIsAbandoned(bool stream)
    {
        using var cts = new CancellationTokenSource();
        var body = new GeneratedStream(0, hangAtEnd: true, ignoresToken: true);
        var content = new GeneratedContent([], hangAtEnd: true);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(
            stream ? Response(HttpStatusCode.OK, body) : new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        Task<OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>>> call = Client(handler).ListTemplatesAsync(cts.Token);
        await (stream ? body.Hanging : content.Hanging).WaitAsync(TimeSpan.FromSeconds(10));
        await cts.CancelAsync();
        Exception? exception = await Record.ExceptionAsync(() => call.WaitAsync(TimeSpan.FromSeconds(10)));

        exception.ShouldBeAssignableTo<OperationCanceledException>()!.CancellationToken.ShouldBe(cts.Token);
    }

    [Fact]
    public async Task GivenABodyReadThatIgnoresItsTokenStallsPastHttpClientTimeout_WhenReading_ThenThrowsTimeoutAsHttpClientDoes()
    {
        var body = new GeneratedStream(0, hangAtEnd: true, ignoresToken: true);
        var handler = new FakeHttpMessageHandler().RespondWith(_ => Task.FromResult(Response(HttpStatusCode.OK, body)));
        var client = new OpenEhrClient(new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(200) }, OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")));

        Exception? exception = await Record.ExceptionAsync(() => client.ListTemplatesAsync().WaitAsync(TimeSpan.FromSeconds(10)));

        exception.ShouldBeOfType<TaskCanceledException>().InnerException.ShouldBeOfType<TimeoutException>();
    }

    private static OpenEhrClient Client(FakeHttpMessageHandler handler)
        => new(new HttpClient(handler) { MaxResponseContentBufferSize = Limit }, OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")));

    private static HttpResponseMessage Response(HttpStatusCode status, Stream body)
    {
        var content = new StreamContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        // Explicitly unknown, so even a seekable stream is sent without a Content-Length.
        content.Headers.ContentLength = null;
        return new HttpResponseMessage(status) { Content = content };
    }
}
