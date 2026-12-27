// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers.Binary;
using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Errors;

public sealed class OpenEhrExceptionMiddlewareTests
{
    private const string SecretUser = "kiteZq7user";
    private const string ProviderMessage = $"Cannot open database \"ZqDbSecret\" requested by the login. Login failed for user '{SecretUser}'.";
    private const string PathSecret = "Zq7";
    private const string OuterMessage = @"Could not read C:\Secret\Zq7Path\patient.json for the request.";
    private const string InnerMessage = "Could not open /srv/Zq7Inner/opt.xml.";

    public static TheoryData<Exception> StoredTemplateFailures => new()
    {
        UnencodableStoredTemplate(),
    };

    // Only the stored-template exceptions get the stored-template answer: an XML, encoder or OPT parse failure from
    // anywhere else is no evidence of a broken stored template, so it is an unexpected error like any other.
    public static TheoryData<Exception> OtherXmlFailures => new()
    {
        ParseFailure(),
        new System.Xml.XmlException("secret-detail <concept>Vital</concept>", null, 3, 7),
        new System.Text.EncoderFallbackException("secret-detail"),
    };

    // An exception's message, its inner exceptions' messages and its stack's source file names can carry file-system paths
    // and request data; a provider given the exception renders all of them.
    public static TheoryData<Exception, string> UnhandledFailures => new()
    {
        {
            new InvalidOperationException(OuterMessage, new IOException(InnerMessage)),
            "System.InvalidOperationException, System.IO.IOException"
        },
        {
            new AggregateException(OuterMessage, new IOException(InnerMessage), new InvalidOperationException(OuterMessage, new FileNotFoundException(InnerMessage))),
            "System.AggregateException, System.IO.IOException, System.InvalidOperationException, System.IO.FileNotFoundException"
        },
    };

    // What a failure after a client abort typically is (a reset connection, a cancellation), with values in its messages.
    public static TheoryData<Exception, string> ClientAbortFailures => new()
    {
        { new IOException(OuterMessage, new IOException(InnerMessage)), "System.IO.IOException, System.IO.IOException" },
        {
            new OperationCanceledException(OuterMessage, new IOException(InnerMessage)),
            "System.OperationCanceledException, System.IO.IOException"
        },
        {
            new TaskCanceledException(OuterMessage, new TimeoutException(InnerMessage)),
            "System.Threading.Tasks.TaskCanceledException, System.TimeoutException"
        },
    };

    [Theory]
    [MemberData(nameof(StoredTemplateFailures))]
    public async Task GivenAStoredTemplateThatNoLongerReads_WhenItEscapesAHandler_ThenAFixed500AndAnErrorLogOfItsTypeAndTraceIdOnly(Exception failure)
    {
        DefaultHttpContext context = CreateContext();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        ReadBody(context).ShouldBe("""{"message":"A stored template could not be read. Trace id: trace-123","code":500,"errors":[]}""");
        ShouldLogTypesAndTraceIdOnly(logger, "A stored template could not be read", failure.GetType().FullName!);
    }

    // A stored template that no longer parses is named in the log by its template id, so an operator can find it (for
    // example one a parser upgrade's tighter bounds no longer accept); the response still carries the fixed text only.
    [Fact]
    public async Task GivenAStoredTemplateThatNoLongerParses_WhenItEscapesAHandler_ThenAFixed500AndAnErrorLogNamingItsTenantAndTemplateId()
    {
        (DefaultHttpContext context, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync("broken", tenant: 7);

        context.Response.StatusCode.ShouldBe(500);
        ReadBody(context).ShouldBe("""{"message":"A stored template could not be read. Trace id: trace-123","code":500,"errors":[]}""");
        (LogLevel level, string message, Exception? exception) = logger.Entries.ShouldHaveSingleItem();
        level.ShouldBe(LogLevel.Error);
        exception.ShouldBeNull();
        string types = typeof(StoredTemplateUnparseableException).FullName!;
        message.ShouldStartWith($"A stored template could not be read; trace id trace-123. Tenant id: 7. Template id: broken. Exception types: {types}. Stack frames:");
        IReadOnlyDictionary<string, string?> state = logger.States.ShouldHaveSingleItem();
        state["TenantId"].ShouldBe("7");
        state["TemplateId"].ShouldBe("broken");
        logger.Texts.ShouldAllBe(text => !text.Contains("secret-detail", StringComparison.Ordinal) && !text.Contains(".cs:line", StringComparison.Ordinal));
    }

    // A template id is unique only within its tenant, so the line names the tenant the request resolved to (the Api's
    // TenantContext feature, which the tenant resolution middleware sets on the same HttpContext). A request with no
    // tenant context says so rather than naming a tenant.
    [Fact]
    public async Task GivenAStoredTemplateThatNoLongerParsesOnARequestWithoutATenant_WhenItEscapesAHandler_ThenTheLogSaysTheTenantIsUnresolved()
    {
        (_, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync("broken");

        (_, string message, _) = logger.Entries.ShouldHaveSingleItem();
        message.ShouldContain(". Tenant id: unresolved. Template id: broken. ");
    }

    // The template id is client-supplied text: a text sink renders the structured value, so a line break in it would split
    // or forge a log line. Every character that could is written as \uXXXX, so the id stays recognisable and no raw CR, LF
    // or other control character reaches the entry, in its message or its structured state.
    [Fact]
    public async Task GivenATemplateIdWithLineBreaks_WhenItsStoredTemplateNoLongerParses_ThenTheLogHasNoRawLineBreakAndTheIdIsRecognisable()
    {
        const string forged = "tpl\r\n2026-01-01 Error: Forged entry\u2028\u0085more";

        (_, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync(forged, tenant: 3);

        (_, string message, _) = logger.Entries.ShouldHaveSingleItem();
        const string escaped = @"tpl\u000D\u000A2026-01-01 Error: Forged entry\u2028\u0085more";
        message.ShouldContain($". Template id: {escaped}. Exception types: ");
        logger.States.ShouldHaveSingleItem()["TemplateId"].ShouldBe(escaped);
        string header = message[..message.IndexOf("Stack frames:", StringComparison.Ordinal)];
        header.IndexOfAny(['\r', '\n', '\u2028', '\u0085']).ShouldBe(-1);
        IReadOnlyDictionary<string, string?> state = logger.States.ShouldHaveSingleItem();
        new[] { state["TenantId"]!, state["TemplateId"]! }.ShouldAllBe(value => !value.Any(char.IsControl) && !value.Contains('\u2028'));
    }

    // Control, format (bidirectional overrides), unpaired surrogate and backslash characters: the rule writes each as
    // \uXXXX, so the escaping is unambiguous (a literal backslash-u in an id is not mistaken for an escape).
    [Theory]
    [InlineData("a\tb", @"a\u0009b")]
    [InlineData("a\u0000b", @"a\u0000b")]
    [InlineData("a\u202Eb", @"a\u202Eb")]
    [InlineData("a\\u000Ab", @"a\u005Cu000Ab")]
    [InlineData("caf\u00E9 \U0001F600", "caf\u00E9 \U0001F600")]
    public async Task GivenATemplateIdWithUnsafeCharacters_WhenItsStoredTemplateNoLongerParses_ThenEachIsEscapedAndTheRestIsKept(string templateId, string logged)
    {
        (_, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync(templateId, tenant: 3);

        logger.States.ShouldHaveSingleItem()["TemplateId"].ShouldBe(logged);
    }

    // Not in the theory above: a lone surrogate does not survive a theory's serialization of its data.
    [Fact]
    public async Task GivenATemplateIdWithUnpairedSurrogates_WhenItsStoredTemplateNoLongerParses_ThenEachIsEscapedAndAPairIsKept()
    {
        (_, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync("a\uD800b\uDC00c\U0001F600", tenant: 3);

        logger.States.ShouldHaveSingleItem()["TemplateId"].ShouldBe("a\\uD800b\\uDC00c\U0001F600");
    }

    // Stores can hold ids from before the cap on their length (the Api README, Template id length), and the log bounds
    // what it writes: at most 128 characters of the id, then a marker with the length it was.
    [Fact]
    public async Task GivenAnOverlongTemplateId_WhenItsStoredTemplateNoLongerParses_ThenTheLogHoldsItsStartAndAMarkerOfItsLength()
    {
        string templateId = new string('a', 128) + new string('b', 5000);

        (_, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync(templateId, tenant: 3);

        string logged = logger.States.ShouldHaveSingleItem()["TemplateId"]!;
        logged.ShouldBe($"{new string('a', 128)}...[truncated, 5128 characters, sha256 {Sha256Prefix(templateId)}]");
        logger.Texts.ShouldAllBe(text => !text.Contains("bbbbb", StringComparison.Ordinal));
    }

    // Truncation alone would log two ids that share their first 128 characters and their length alike; the marker also
    // carries the first 16 hex digits of the SHA-256 of the whole id's UTF-16 code units, which tells them apart.
    [Fact]
    public async Task GivenTwoOverlongTemplateIdsWithTheSameStartAndLength_WhenTheirStoredTemplatesNoLongerParse_ThenTheyAreLoggedDifferently()
    {
        string first = new string('a', 128) + new string('b', 200);
        string second = new string('a', 128) + new string('b', 199) + "c";

        (_, RecordingLogger firstLogger) = await InvokeWithUnparseableTemplateAsync(first, tenant: 3);
        (_, RecordingLogger secondLogger) = await InvokeWithUnparseableTemplateAsync(second, tenant: 3);

        string firstLogged = firstLogger.States.ShouldHaveSingleItem()["TemplateId"]!;
        string secondLogged = secondLogger.States.ShouldHaveSingleItem()["TemplateId"]!;
        firstLogged.ShouldNotBe(secondLogged);
        firstLogged.ShouldBe($"{new string('a', 128)}...[truncated, 328 characters, sha256 {Sha256Prefix(first)}]");
        secondLogged.ShouldBe($"{new string('a', 128)}...[truncated, 328 characters, sha256 {Sha256Prefix(second)}]");
    }

    // A supplementary scalar is classified as one character: a format one (a language tag, U+E0001, invisible in most
    // renderings) is escaped as its two code units, while a letter or emoji outside the BMP is kept.
    [Theory]
    [InlineData("a\U000E0001b", @"a\uDB40\uDC01b")]
    [InlineData("a\U000E007Fb", @"a\uDB40\uDC7Fb")]
    [InlineData("a\U00010400b", "a\U00010400b")]
    public async Task GivenATemplateIdWithASupplementaryCharacter_WhenItsStoredTemplateNoLongerParses_ThenAFormatOneIsEscapedAndOthersAreKept(string templateId, string logged)
    {
        (_, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync(templateId, tenant: 3);

        logger.States.ShouldHaveSingleItem()["TemplateId"].ShouldBe(logged);
    }

    // The bound never cuts a surrogate pair in two (a lone half would be written as an escape, falsely).
    [Fact]
    public async Task GivenATemplateIdWhoseBoundFallsInASurrogatePair_WhenItsStoredTemplateNoLongerParses_ThenThePairIsKeptWholeOrDropped()
    {
        string templateId = new string('a', 127) + "\U0001F600" + "tail";

        (_, RecordingLogger logger) = await InvokeWithUnparseableTemplateAsync(templateId, tenant: 3);

        logger.States.ShouldHaveSingleItem()["TemplateId"].ShouldBe($"{new string('a', 127)}...[truncated, 133 characters, sha256 {Sha256Prefix(templateId)}]");
    }

    [Theory]
    [MemberData(nameof(UnhandledFailures))]
    public async Task GivenAnUnhandledExceptionWithPathsInItsMessages_WhenItEscapesAHandler_ThenTheGeneric500AndAnErrorLogOfItsTypesAndTraceIdOnly(
        Exception failure, string exceptionTypes)
    {
        DefaultHttpContext context = CreateContext();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        string body = ReadBody(context);
        body.ShouldBe("""{"message":"An unexpected error occurred. Trace id: trace-123","code":500,"errors":[]}""");
        body.ShouldNotContain(PathSecret);
        ShouldLogTypesAndTraceIdOnly(logger, "Unhandled exception", exceptionTypes);
        Lifetime(context).Aborted.ShouldBeFalse();
    }

    // No error body can follow a started response. Any exception leaving the middleware, even a fresh one of fixed text,
    // would be logged by the server with its stack, which names source files; the request is aborted instead, which the
    // client sees as a failed response.
    [Theory]
    [MemberData(nameof(UnhandledFailures))]
    public async Task GivenResponseAlreadyStarted_WhenAnExceptionWithPathsInItsMessagesEscapes_ThenTheRequestIsAbortedWithoutAnExceptionAndTheLogHasItsTypesAndTraceIdOnly(
        Exception failure, string exceptionTypes)
    {
        DefaultHttpContext context = CreateContext();
        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        await middleware.InvokeAsync(context);

        Lifetime(context).Aborted.ShouldBeTrue();
        ShouldLogTypesAndTraceIdOnly(logger, "Unhandled exception after the response started", exceptionTypes);
    }

    [Theory]
    [MemberData(nameof(OtherXmlFailures))]
    public async Task GivenAnXmlFailureThatIsNotAStoredTemplate_WhenItEscapesAHandler_ThenTheGeneric500(Exception failure)
    {
        DefaultHttpContext context = CreateContext();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        ReadBody(context).ShouldBe("""{"message":"An unexpected error occurred. Trace id: trace-123","code":500,"errors":[]}""");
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
    public async Task GivenCancellationAfterClientAbort_WhenInvoked_ThenTheRequestIsAbortedWithoutBody()
    {
        DefaultHttpContext context = CreateContext();
        using var cts = new CancellationTokenSource();
        context.RequestAborted = cts.Token;
        await cts.CancelAsync();
        var middleware = new OpenEhrExceptionMiddleware(
            _ => throw new OperationCanceledException(cts.Token),
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Lifetime(context).Aborted.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status499ClientClosedRequest);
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

    // A negotiated request's answer depends on Accept even when the handler fails (a body over the limit is a 413), so a
    // cache must still key on it; nothing else the handler set for the response it never wrote survives the reset.
    [Fact]
    public async Task GivenANegotiatedRequestWhoseHandlerSetPartialHeaders_WhenItThrowsA413_ThenOnlyVarySurvivesTheReset()
    {
        DefaultHttpContext context = CreateContext();
        var middleware = new OpenEhrExceptionMiddleware(
            innerContext =>
            {
                innerContext.Response.Headers.Vary = "Accept";
                innerContext.Response.Headers.ETag = "\"stale\"";
                innerContext.Response.Headers.Location = "/stale";
                throw new BadHttpRequestException("secret-detail", StatusCodes.Status413PayloadTooLarge);
            },
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(413);
        context.Response.Headers.Vary.ToArray().ShouldBe(["Accept"]);
        context.Response.Headers.ContainsKey("ETag").ShouldBeFalse();
        context.Response.Headers.ContainsKey("Location").ShouldBeFalse();
    }

    // Vary is kept only where the failure is the client's malformed request, which the negotiation filter has already
    // answered for; any other failure is a fresh 500 with no claim about the request's negotiation.
    [Fact]
    public async Task GivenANegotiatedRequestWhoseHandlerSetVary_WhenItThrowsAnUnexpectedException_ThenVaryDoesNotSurviveTheReset()
    {
        DefaultHttpContext context = CreateContext();
        var middleware = new OpenEhrExceptionMiddleware(
            innerContext =>
            {
                innerContext.Response.Headers.Vary = "Accept";
                throw new InvalidOperationException("secret-detail");
            },
            NullLogger<OpenEhrExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        context.Response.Headers.ContainsKey("Vary").ShouldBeFalse();
    }

    // A client that has gone away gets no body and no Error entry, whatever the failure, a cancellation included (its
    // message and inner exceptions can carry values as well as any other's). No exception leaves the middleware: the server
    // would log it, and hand it to its diagnostic listeners, with its messages or its stack. The request is aborted with
    // the client-closed status, and only the failure's types and the trace id are logged, at Debug.
    [Theory]
    [MemberData(nameof(UnhandledFailures))]
    [MemberData(nameof(ClientAbortFailures))]
    public async Task GivenAnExceptionWithPathsInItsMessagesAfterClientAbort_WhenItEscapesAHandler_ThenTheRequestIsAbortedWithoutAnExceptionAndOnlyItsTypesAreLogged(
        Exception failure, string exceptionTypes)
    {
        DefaultHttpContext context = CreateContext();
        using var cts = new CancellationTokenSource();
        context.RequestAborted = cts.Token;
        await cts.CancelAsync();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        // Shouldly's ThrowAsync reports a cancelled task as a TaskCanceledException of its own; the outcome itself is needed.
        Exception? escaped = await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        escaped.ShouldBeNull();
        Lifetime(context).Aborted.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status499ClientClosedRequest);
        context.Response.Body.Length.ShouldBe(0);
        (LogLevel level, string message, Exception? exception) = logger.Entries.ShouldHaveSingleItem();
        level.ShouldBe(LogLevel.Debug);
        exception.ShouldBeNull();
        message.ShouldBe($"The request was aborted during a failure; trace id trace-123. Exception types: {exceptionTypes}.");
        logger.Texts.ShouldAllBe(text => !text.Contains(PathSecret, StringComparison.OrdinalIgnoreCase));
    }

    // Every failure the middleware answers with a body, each logged first under its own line.
    public static TheoryData<Exception, string> ErrorBodyFailures => new()
    {
        { new InvalidOperationException(OuterMessage, new IOException(InnerMessage)), "Unhandled exception; trace id trace-123." },
        { new ProviderException(18456), "A database operation failed; trace id trace-123." },
        { UnparseableStoredTemplate(), "A stored template could not be read; trace id trace-123." },
        { new BadHttpRequestException(OuterMessage, StatusCodes.Status413PayloadTooLarge), "Rejected a malformed request with status 413; trace id trace-123." },
    };

    // Writing the error body can fail in turn (the body stream fails), with values in the write failure's messages. That
    // exception leaving the middleware would be logged by the server, and handed to its diagnostic listeners, with its
    // stack; so it is logged as its types, the trace id and its frames, without the exception, and the request is aborted.
    [Theory]
    [MemberData(nameof(ErrorBodyFailures))]
    public async Task GivenAFailureAnsweredWithABody_WhenWritingTheBodyFails_ThenTheRequestIsAbortedWithoutAnExceptionAndTheWriteFailureIsLoggedWithoutItsText(
        Exception failure, string firstLine)
    {
        DefaultHttpContext context = CreateContext();
        context.Response.Body = new FailingBody(() => new IOException(OuterMessage, new IOException(InnerMessage)));
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        Exception? escaped = await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        escaped.ShouldBeNull();
        Lifetime(context).Aborted.ShouldBeTrue();
        logger.Entries.Count.ShouldBe(2);
        logger.Entries[0].Message.ShouldStartWith(firstLine);
        (LogLevel level, string message, Exception? exception) = logger.Entries[1];
        level.ShouldBe(LogLevel.Error);
        exception.ShouldBeNull();
        message.ShouldStartWith("Writing the error response failed; trace id trace-123. Exception types: System.IO.IOException, System.IO.IOException. Stack frames:");
        logger.Entries.ShouldAllBe(entry => entry.Exception == null);
        logger.Texts.ShouldAllBe(text => !text.Contains(PathSecret, StringComparison.OrdinalIgnoreCase) && !text.Contains(".cs:line", StringComparison.Ordinal));
    }

    // A client that goes away while the error body is written gets what any client abort gets: no Error entry for the
    // write, the client-closed status as nothing was sent, a Debug entry of the types only, and an aborted request.
    [Fact]
    public async Task GivenAClientAbortWhileTheErrorBodyIsWritten_WhenTheWriteFails_ThenItIsHandledAsAClientAbort()
    {
        DefaultHttpContext context = CreateContext();
        using var cts = new CancellationTokenSource();
        context.RequestAborted = cts.Token;
        context.Response.Body = new FailingBody(() =>
        {
            cts.Cancel();

            return new IOException(OuterMessage);
        });
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw new InvalidOperationException(OuterMessage), logger);

        Exception? escaped = await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        escaped.ShouldBeNull();
        Lifetime(context).Aborted.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status499ClientClosedRequest);
        logger.Levels.ShouldBe([LogLevel.Error, LogLevel.Debug]);
        logger.Entries[0].Message.ShouldStartWith("Unhandled exception; trace id trace-123.");
        logger.Entries[1].ShouldBe((
            LogLevel.Debug,
            "The request was aborted during a failure; trace id trace-123. Exception types: System.IO.IOException.",
            (Exception?)null));
        logger.Texts.ShouldAllBe(text => !text.Contains(PathSecret, StringComparison.OrdinalIgnoreCase));
    }

    // A provider's message can name the login, database or server, as can the messages of exceptions wrapping it. None
    // reaches the log or the body: the log line is fixed, with the trace id, the type of every exception in the chain
    // (inner and aggregated ones included, outermost first) and the database exceptions' error codes.
    public static TheoryData<Exception, string, string> DatabaseFailures => new()
    {
        { new ProviderException(18456), typeof(ProviderException).FullName!, "18456" },
        {
            new ProviderException(18456, new InvalidOperationException(ProviderMessage)),
            $"{typeof(ProviderException).FullName}, System.InvalidOperationException",
            "18456"
        },
        {
            new InvalidOperationException(ProviderMessage, new ProviderException(4060)),
            $"System.InvalidOperationException, {typeof(ProviderException).FullName}",
            "4060"
        },
        {
            new AggregateException(ProviderMessage, new ProviderException(53), new InvalidOperationException(ProviderMessage, new ProviderException(4060))),
            $"System.AggregateException, {typeof(ProviderException).FullName}, System.InvalidOperationException, {typeof(ProviderException).FullName}",
            "53, 4060"
        },
    };

    [Theory]
    [MemberData(nameof(DatabaseFailures))]
    public async Task GivenADatabaseFailure_WhenItEscapesAHandler_ThenTheGeneric500AndAFixedLogLineWithoutItsText(
        Exception failure, string exceptionTypes, string errorNumbers)
    {
        DefaultHttpContext context = CreateContext();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, logger);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        ReadBody(context).ShouldBe("""{"message":"An unexpected error occurred. Trace id: trace-123","code":500,"errors":[]}""");
        logger.Entries.ShouldHaveSingleItem().ShouldBe((
            LogLevel.Error,
            $"A database operation failed; trace id trace-123. Exception types: {exceptionTypes}. Database error numbers: {errorNumbers}.",
            (Exception?)null));
    }

    // A provider that keeps its numbers outside DbException.ErrorCode (SqlClient) supplies them through the host's describer.
    [Fact]
    public async Task GivenADatabaseErrorDescriber_WhenADatabaseFailureEscapes_ThenTheLogLineHasItsNumbers()
    {
        DefaultHttpContext context = CreateContext();
        var logger = new RecordingLogger();
        IDatabaseErrorDescriber describer = Substitute.For<IDatabaseErrorDescriber>();
        describer.ErrorNumbers(Arg.Any<DbException>()).Returns([18456, 4060]);
        var middleware = new OpenEhrExceptionMiddleware(_ => throw new ProviderException(-2146232060), logger, describer);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(500);
        logger.Entries.ShouldHaveSingleItem().Message.ShouldBe(
            $"A database operation failed; trace id trace-123. Exception types: {typeof(ProviderException).FullName}. Database error numbers: 18456, 4060.");
    }

    // No error body can follow a started response, and any exception leaving the middleware would be logged by the server
    // with its stack; the request is aborted instead.
    [Fact]
    public async Task GivenResponseAlreadyStarted_WhenADatabaseFailureEscapes_ThenTheRequestIsAbortedWithoutAnExceptionAndAFixedLineIsLogged()
    {
        DefaultHttpContext context = CreateContext();
        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw new ProviderException(18456, new InvalidOperationException(ProviderMessage)), logger);

        await middleware.InvokeAsync(context);

        Lifetime(context).Aborted.ShouldBeTrue();
        logger.Entries.ShouldHaveSingleItem().ShouldBe((
            LogLevel.Error,
            $"A database operation failed after the response started; trace id trace-123. Exception types: {typeof(ProviderException).FullName}, System.InvalidOperationException. Database error numbers: 18456.",
            (Exception?)null));
    }

    // A client that has gone away gets no body and no Error entry, as for any failure; no exception leaves the middleware.
    [Fact]
    public async Task GivenADatabaseFailureAfterClientAbort_WhenInvoked_ThenTheRequestIsAbortedWithoutAnExceptionAndNothingIsLoggedAtError()
    {
        DefaultHttpContext context = CreateContext();
        using var cts = new CancellationTokenSource();
        context.RequestAborted = cts.Token;
        await cts.CancelAsync();
        var logger = new RecordingLogger();
        var middleware = new OpenEhrExceptionMiddleware(_ => throw new ProviderException(18456), logger);

        Exception? escaped = await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        escaped.ShouldBeNull();
        Lifetime(context).Aborted.ShouldBeTrue();
        context.Response.Body.Length.ShouldBe(0);
        logger.Levels.ShouldNotContain(LogLevel.Error);
        logger.Levels.ShouldNotContain(LogLevel.Critical);
        logger.Entries.ShouldAllBe(entry => !entry.Message.Contains(SecretUser, StringComparison.OrdinalIgnoreCase));
    }

    // The middleware hands the host no exception for a failure it handles, so hosting's request metric and activity would
    // carry no error.type (or, for a 500, only the status). The middleware names the failure's type instead, and only its
    // type: the first failure handled for the request (a failure writing its error body does not replace it), never a
    // message, and the activity's status is Error without a description.
    public static TheoryData<string, Exception, string> HandledFailures => new()
    {
        { "error body written", new InvalidOperationException(OuterMessage, new IOException(InnerMessage)), "System.InvalidOperationException" },
        { "error body written", UnparseableStoredTemplate(), typeof(StoredTemplateUnparseableException).FullName! },
        { "error body written", new ProviderException(18456, new InvalidOperationException(ProviderMessage)), typeof(ProviderException).FullName! },
        { "response started", new InvalidOperationException(OuterMessage, new IOException(InnerMessage)), "System.InvalidOperationException" },
        { "response started", new ProviderException(18456), typeof(ProviderException).FullName! },
        { "client aborted", new OperationCanceledException(OuterMessage, new IOException(InnerMessage)), "System.OperationCanceledException" },
        { "client aborted", new ProviderException(18456), typeof(ProviderException).FullName! },
        { "error body write fails", new InvalidOperationException(OuterMessage), "System.InvalidOperationException" },
        { "error body write fails", new BadHttpRequestException(OuterMessage, StatusCodes.Status413PayloadTooLarge), "System.IO.IOException" },
    };

    [Theory]
    [MemberData(nameof(HandledFailures))]
    public async Task GivenAHandledFailure_WhenTheRequestEnds_ThenItsMetricTagsAndActivityNameTheFailureTypeOnly(
        string outcome, Exception failure, string errorType)
    {
        DefaultHttpContext context = CreateContext();
        var metrics = new RecordingMetricsTagsFeature();
        context.Features.Set<IHttpMetricsTagsFeature>(metrics);
        using var cts = new CancellationTokenSource();
        switch (outcome)
        {
            case "response started":
                context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
                break;
            case "client aborted":
                context.RequestAborted = cts.Token;
                await cts.CancelAsync();
                break;
            case "error body write fails":
                context.Response.Body = new FailingBody(() => new IOException(OuterMessage, new IOException(InnerMessage)));
                break;
        }

        var middleware = new OpenEhrExceptionMiddleware(_ => throw failure, new RecordingLogger());
        using var activity = new Activity("request");
        activity.Start();

        await middleware.InvokeAsync(context);

        metrics.Tags.ShouldBe([new KeyValuePair<string, object?>("error.type", errorType)]);
        activity.TagObjects.ShouldBe([new KeyValuePair<string, object?>("error.type", errorType)]);
        activity.Status.ShouldBe(ActivityStatusCode.Error);
        activity.StatusDescription.ShouldBeNull();
    }

    // A malformed request answered with its 4xx is the client's error, not the server's: no error.type, as hosting would
    // record none for it.
    [Fact]
    public async Task GivenABadRequestAnsweredWithItsStatus_WhenTheRequestEnds_ThenNoErrorTypeIsTagged()
    {
        DefaultHttpContext context = CreateContext();
        var metrics = new RecordingMetricsTagsFeature();
        context.Features.Set<IHttpMetricsTagsFeature>(metrics);
        var middleware = new OpenEhrExceptionMiddleware(_ => throw new BadHttpRequestException(OuterMessage, StatusCodes.Status413PayloadTooLarge), new RecordingLogger());
        using var activity = new Activity("request");
        activity.Start();

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
        metrics.Tags.ShouldBeEmpty();
        activity.TagObjects.ShouldBeEmpty();
        activity.Status.ShouldBe(ActivityStatusCode.Unset);
    }

    // The one Error entry names the trace id and the type of every exception in the chain, and lists the frames of each as
    // method signatures; no message, exception object or source file name reaches any logged text.
    private static void ShouldLogTypesAndTraceIdOnly(RecordingLogger logger, string prefix, string exceptionTypes)
    {
        (LogLevel level, string message, Exception? exception) = logger.Entries.ShouldHaveSingleItem();
        level.ShouldBe(LogLevel.Error);
        exception.ShouldBeNull();
        message.ShouldStartWith($"{prefix}; trace id trace-123. Exception types: {exceptionTypes}. Stack frames:");
        message.ShouldContain("   at Ignixa.OpenEhr.Api.Errors.OpenEhrExceptionMiddleware.InvokeAsync(HttpContext context)");
        IReadOnlyDictionary<string, string?> state = logger.States.ShouldHaveSingleItem();
        state["TraceId"].ShouldBe("trace-123");
        state["ExceptionTypes"].ShouldBe(exceptionTypes);
        logger.Texts.ShouldAllBe(text => !text.Contains(PathSecret, StringComparison.OrdinalIgnoreCase) && !text.Contains(".cs:line", StringComparison.Ordinal));
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext { TraceIdentifier = "trace-123" };
        context.Features.Set<IHttpRequestLifetimeFeature>(new RecordingLifetimeFeature());
        context.Response.Body = new MemoryStream();

        return context;
    }

    private static RecordingLifetimeFeature Lifetime(DefaultHttpContext context) =>
        (RecordingLifetimeFeature)context.Features.GetRequiredFeature<IHttpRequestLifetimeFeature>();

    // The exception's constructor is internal to the parser, so one is obtained the way a stored OPT would produce it.
    private static OperationalTemplateParseException ParseFailure()
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<template xmlns=\"http://schemas.openehr.org/v1\"><secret-detail/></template>"));

        return Should.Throw<OperationalTemplateParseException>(() => OperationalTemplateParser.Parse(stream));
    }

    // The catalog is the only producer of this exception: it is obtained from a store holding text that is not XML.
    private static StoredTemplateUnparseableException UnparseableStoredTemplate(string templateId = "broken")
    {
        ITemplateStore store = Substitute.For<ITemplateStore>();
        store.GetAsync(Arg.Any<TenantId>(), templateId, Arg.Any<CancellationToken>())
            .Returns(new TemplateRecord(templateId, "<template><secret-detail>", "c", "a", DateTimeOffset.UnixEpoch));
        var catalog = new TemplateCatalog(store, new OpenEhrApplicationOptions());

        return Should.Throw<StoredTemplateUnparseableException>(() => catalog.GetAsync(new TenantId(1), templateId, CancellationToken.None));
    }

    private static async Task<(DefaultHttpContext Context, RecordingLogger Logger)> InvokeWithUnparseableTemplateAsync(string templateId, int? tenant = null)
    {
        DefaultHttpContext context = CreateContext();
        if (tenant is { } tenantId)
        {
            context.Features.Set(new TenantContext(new TenantId(tenantId)));
        }

        var logger = new RecordingLogger();
        StoredTemplateUnparseableException failure = UnparseableStoredTemplate(templateId);
        await new OpenEhrExceptionMiddleware(_ => throw failure, logger).InvokeAsync(context);

        return (context, logger);
    }

    /// <summary>The first 16 lowercase hex digits of the SHA-256 of <paramref name="text"/>'s UTF-16 code units, little-endian.</summary>
    private static string Sha256Prefix(string text)
    {
        var bytes = new byte[text.Length * 2];
        for (int i = 0; i < text.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), text[i]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 8));
    }

    private static StoredTemplateUnencodableException UnencodableStoredTemplate() =>
        Should.Throw<StoredTemplateUnencodableException>(() => TemplateXmlEncoding.Encode("<template>secret-detail\uD800</template>"));

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);

        return reader.ReadToEnd();
    }

    private sealed class RecordingLogger : ILogger<OpenEhrExceptionMiddleware>
    {
        public List<LogLevel> Levels { get; } = [];

        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        /// <summary>Each entry's structured state values (what a structured exporter records), keyed by placeholder.</summary>
        public List<IReadOnlyDictionary<string, string?>> States { get; } = [];

        /// <summary>Every message, exception text and state value logged, for asserting that none carries a value.</summary>
        public IEnumerable<string> Texts =>
            Entries.SelectMany(entry => new[] { entry.Message, entry.Exception?.ToString() })
                .Concat(States.SelectMany(state => state.Values))
                .OfType<string>();

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            Entries.Add((logLevel, formatter(state, exception), exception));
            States.Add(state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.ToDictionary(value => value.Key, value => value.Value?.ToString())
                : new Dictionary<string, string?>());
        }
    }

    // A provider exception whose message, like SqlClient's, names the login and the database.
    private sealed class ProviderException(int errorCode, Exception? inner = null) : DbException(ProviderMessage, inner)
    {
        public override int ErrorCode => errorCode;
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    // A response body whose every write fails with a fresh exception from failure.
    private sealed class FailingBody(Func<Exception> failure) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw failure();

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw failure();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw failure();
    }

    // Records whether the middleware aborted the request (HttpContext.Abort), which a server turns into a reset connection
    // or stream.
    private sealed class RecordingLifetimeFeature : IHttpRequestLifetimeFeature
    {
        public CancellationToken RequestAborted { get; set; }

        public bool Aborted { get; private set; }

        public void Abort() => Aborted = true;
    }

    // The tags hosting adds to its request metrics (http.server.request.duration) when the request ends.
    private sealed class RecordingMetricsTagsFeature : IHttpMetricsTagsFeature
    {
        public ICollection<KeyValuePair<string, object?>> Tags { get; } = [];

        public bool MetricsDisabled { get; set; }
    }
}
