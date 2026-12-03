// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ignixa.OpenEhr.Api.Tests.Errors;

public sealed class OpenEhrExceptionMiddlewareTests
{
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

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);

        return reader.ReadToEnd();
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}
