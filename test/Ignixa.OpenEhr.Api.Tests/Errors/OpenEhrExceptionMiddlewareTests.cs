// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Templates;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ignixa.OpenEhr.Api.Tests.Errors;

public sealed class OpenEhrExceptionMiddlewareTests
{
    public static TheoryData<Exception> StoredTemplateFailures => new()
    {
        ParseFailure(),
        new System.Xml.XmlException("secret-detail <concept>Vital</concept>", null, 3, 7),
        new System.Text.EncoderFallbackException("secret-detail"),
    };

    [Theory]
    [MemberData(nameof(StoredTemplateFailures))]
    public async Task GivenAStoredTemplateThatNoLongerReads_WhenItEscapesAHandler_ThenAFixed500AndAnErrorLog(Exception failure)
    {
        DefaultHttpContext context = CreateContext();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        ReadBody(context).ShouldBe("""{"message":"A stored template could not be read. Trace id: trace-123","code":500,"errors":[]}""");
        logger.Levels.ShouldContain(LogLevel.Error);
    }

    [Fact]
    public async Task GivenUnhandledException_WhenInvoked_ThenWrites500WithTraceIdAndNoDetails()
    {
        DefaultHttpContext context = CreateContext();
        var middleware = new OpenEhrExceptionMiddleware(
            _ => throw new InvalidOperationException("secret-detail"),
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        string body = ReadBody(context);
        body.ShouldBe("""{"message":"An unexpected error occurred. Trace id: trace-123","code":500,"errors":[]}""");
    }

    [Fact]
    public async Task GivenBadHttpRequest_WhenInvoked_ThenWritesItsStatusWithGenericMessage()
    {
        DefaultHttpContext context = CreateContext();
        var middleware = new OpenEhrExceptionMiddleware(
            _ => throw new BadHttpRequestException("secret-detail", StatusCodes.Status413PayloadTooLarge),
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(413);
        ReadBody(context).ShouldBe("""{"message":"Payload Too Large","code":413,"errors":[]}""");
    }

    [Fact]
    public async Task GivenCancellationAfterClientAbort_WhenInvoked_ThenPropagatesWithoutBody()
    {
        DefaultHttpContext context = CreateContext();
        using var cts = new CancellationTokenSource();
        context.RequestAborted = cts.Token;
        await cts.CancelAsync();
        var middleware = new OpenEhrExceptionMiddleware(
            _ => throw new OperationCanceledException(cts.Token),
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await Should.ThrowAsync<OperationCanceledException>(() => middleware.InvokeAsync(context));

        context.Response.Body.Length.ShouldBe(0);
    }

    [Fact]
    public async Task GivenOperationCanceledWithoutClientAbort_WhenInvoked_ThenTreatedAsUnexpectedError()
    {
        DefaultHttpContext context = CreateContext();
        var middleware = new OpenEhrExceptionMiddleware(
            _ => throw new OperationCanceledException("timeout inside a dependency"),
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
    }

    [Fact]
    public async Task GivenHandlerSetPartialHeaders_WhenItThrows_ThenStaleHeadersDoNotSurviveInTheErrorResponse()
    {
        DefaultHttpContext context = CreateContext();
        var middleware = new OpenEhrExceptionMiddleware(
            innerContext =>
            {
                innerContext.Response.Headers.Allow = "OPTIONS";
                innerContext.Response.Headers.ETag = "\"stale\"";
                innerContext.Response.Headers.Location = "/stale";
                innerContext.Response.ContentType = "text/plain";
                throw new InvalidOperationException("secret-detail");
            },
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        context.Response.Headers.ContainsKey("Allow").ShouldBeFalse();
        context.Response.Headers.ContainsKey("ETag").ShouldBeFalse();
        context.Response.Headers.ContainsKey("Location").ShouldBeFalse();
        context.Response.ContentType.ShouldBe("application/json; charset=utf-8");
    }

    [Fact]
    public async Task GivenAnyExceptionAfterClientAbort_WhenInvoked_ThenPropagatesWithoutBodyOrErrorLog()
    {
        DefaultHttpContext context = CreateContext();
        using var cts = new CancellationTokenSource();
        context.RequestAborted = cts.Token;
        await cts.CancelAsync();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw new IOException("connection reset by peer"), logger);

        await Should.ThrowAsync<IOException>(() => middleware.InvokeAsync(context));

        context.Response.Body.Length.ShouldBe(0);
        logger.Levels.ShouldNotContain(LogLevel.Error);
        logger.Levels.ShouldNotContain(LogLevel.Critical);
    }

    [Fact]
    public async Task GivenResponseAlreadyStarted_WhenHandlerThrows_ThenRethrows()
    {
        DefaultHttpContext context = CreateContext();
        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        var middleware = new OpenEhrExceptionMiddleware(
            _ => throw new InvalidOperationException("late failure"),
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() => middleware.InvokeAsync(context));

        thrown.Message.ShouldBe("late failure");
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext { TraceIdentifier = "trace-123" };
        context.Response.Body = new MemoryStream();

        return context;
    }

    // The exception's constructor is internal to the parser, so one is obtained the way a stored OPT would produce it.
    private static OperationalTemplateParseException ParseFailure()
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<template xmlns=\"http://schemas.openehr.org/v1\"><secret-detail/></template>"));

        return Should.Throw<OperationalTemplateParseException>(() => OperationalTemplateParser.Parse(stream));
    }

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);

        return reader.ReadToEnd();
    }

    private sealed class RecordingLogger : ILogger<OpenEhrExceptionMiddleware>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Levels.Add(logLevel);
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}
