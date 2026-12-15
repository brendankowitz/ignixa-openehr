// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Ignixa.OpenEhr.Web.Tests;

// An unexpected failure's messages, and its inner exceptions', can carry file-system paths and request data, and any
// exception's stack names source files. With every category at Trace, no log entry or scope of the host carries them:
// the middleware logs the exception types, the trace id and the stack frames as method signatures, and no exception
// object; when no error body can be written (the response has started, the client has gone away, or writing the body
// fails) it aborts the request instead of letting an exception leave it, so the host has no exception to log or hand to
// diagnostic listeners.
public sealed class UnhandledExceptionLoggingTests
{
    private const string Secret = "Zq7";
    private const string Middleware = "Ignixa.OpenEhr.Api.Errors.OpenEhrExceptionMiddleware";
    private const string Hosting = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private const string Query = "SELECT e/ehr_id/value AS id FROM EHR e";
    private const string TestServer = "TestServer";
    private const string KestrelHttp1 = "Kestrel HTTP/1.1";
    private const string KestrelHttp2 = "Kestrel HTTP/2";
    private const string Unhandled = "unhandled";
    private const string Database = "database";

    public static TheoryData<string, string> StartedResponseFailures => new()
    {
        { TestServer, Unhandled },
        { TestServer, Database },
        { KestrelHttp1, Unhandled },
        { KestrelHttp1, Database },
        { KestrelHttp2, Unhandled },
        { KestrelHttp2, Database },
    };

    public static TheoryData<string, string, string> ErrorBodyWriteFailures => new()
    {
        { "Development", TestServer, Unhandled },
        { "Production", TestServer, Unhandled },
        { "Development", TestServer, Database },
        { "Production", TestServer, Database },
        { "Production", KestrelHttp1, Unhandled },
        { "Production", KestrelHttp2, Unhandled },
    };

    [Fact]
    public async Task GivenEveryCategoryAtTrace_WhenAnExceptionWithPathsInItsMessagesEscapesARequest_ThenNoLogEntryOrScopeCarriesThem()
    {
        IAqlExecutor executor = Substitute.For<IAqlExecutor>();
        executor.ExecuteAsync(
                Arg.Any<TenantId>(),
                Arg.Any<AqlQuery>(),
                Arg.Any<IReadOnlyDictionary<string, object?>>(),
                Arg.Any<int?>(),
                Arg.Any<int?>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<AqlExecutionResult>(new InvalidOperationException(
                @"Could not read C:\Secret\Zq7Path\patient.json for the request.",
                new IOException("Could not open /srv/Zq7Inner/opt.xml."))));
        await using WebFactory factory = new WebFactory()
            .WithSetting("environment", "Development")
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithSetting("Logging:LogLevel:Default", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore.Hosting", "Trace")
            .WithSetting($"Logging:LogLevel:{Hosting}", "Trace")
            .WithContainer(container => container.RegisterInstance(executor).As<IAqlExecutor>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync($"/openehr/v1/query/aql?q={Uri.EscapeDataString(Query)}");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        // The host can return the response before writing the final request event; wait before inspecting captured logs.
        int finished = await factory.Logs.WaitForAsync(entry => entry.Category == Hosting && entry.EventId.Id == 2, 1, TimeSpan.FromSeconds(30));
        finished.ShouldBe(1);
        string traceId = await TraceIdAsync(response);
        RecordedLogEntry logged = factory.Logs.Entries.Single(entry => entry.Category == Middleware && entry.Level == LogLevel.Error);
        logged.Exception.ShouldBeNull();
        logged.Message.ShouldStartWith(
            $"Unhandled exception; trace id {traceId}. Exception types: System.InvalidOperationException, System.IO.IOException. Stack frames:");
        string[] leaks =
        [
            .. factory.Logs.Entries.Where(entry => entry.Texts.Any(text => text.Contains(Secret, StringComparison.OrdinalIgnoreCase)))
                .Select(entry => $"{entry.Category} event {entry.EventId.Id}"),
            .. factory.Logs.Scopes.Where(scope => scope.Contains(Secret, StringComparison.OrdinalIgnoreCase)),
        ];
        leaks.ShouldBeEmpty();
    }

    // The client goes away while the query runs, and the failure that follows carries paths. No body can reach the client,
    // so the middleware ends the request without letting an exception leave it: with every category at Trace, nothing the
    // host logs about the aborted request (the developer exception page, hosting diagnostics) carries them.
    [Fact]
    public async Task GivenEveryCategoryAtTrace_WhenAnExceptionWithPathsInItsMessagesFollowsAClientAbort_ThenNoLogEntryOrScopeCarriesThem()
    {
        using var clientAbort = new CancellationTokenSource();
        IAqlExecutor executor = Substitute.For<IAqlExecutor>();
        executor.ExecuteAsync(
                Arg.Any<TenantId>(),
                Arg.Any<AqlQuery>(),
                Arg.Any<IReadOnlyDictionary<string, object?>>(),
                Arg.Any<int?>(),
                Arg.Any<int?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => FailAfterClientAbortAsync(clientAbort.CancelAsync, call.ArgAt<CancellationToken>(5)));
        await using WebFactory factory = new WebFactory()
            .WithSetting("environment", "Development")
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithSetting("Logging:LogLevel:Default", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore.Hosting", "Trace")
            .WithSetting($"Logging:LogLevel:{Hosting}", "Trace")
            .WithContainer(container => container.RegisterInstance(executor).As<IAqlExecutor>());
        using HttpClient client = factory.CreateClient();

        await Should.ThrowAsync<OperationCanceledException>(
            () => client.GetAsync($"/openehr/v1/query/aql?q={Uri.EscapeDataString(Query)}", clientAbort.Token));

        // The client has its cancellation before the server has finished with the request; the hosting "request finished"
        // event is the last entry the host writes for it.
        int finished = await factory.Logs.WaitForAsync(entry => entry.Category == Hosting && entry.EventId.Id == 2, 1, TimeSpan.FromSeconds(30));
        finished.ShouldBe(1);
        string[] leaks =
        [
            .. factory.Logs.Entries.Where(entry => entry.Texts.Any(text => text.Contains(Secret, StringComparison.OrdinalIgnoreCase)))
                .Select(entry => $"{entry.Category} event {entry.EventId.Id}"),
            .. factory.Logs.Scopes.Where(scope => scope.Contains(Secret, StringComparison.OrdinalIgnoreCase)),
        ];
        leaks.ShouldBeEmpty();
        RecordedLogEntry logged = factory.Logs.Entries.Single(entry => entry.Category == Middleware);
        logged.Level.ShouldBe(LogLevel.Debug);
        logged.Exception.ShouldBeNull();
        logged.Message.ShouldStartWith("The request was aborted during a failure; trace id ");
        logged.Message.ShouldEndWith(". Exception types: System.InvalidOperationException, System.IO.IOException.");
    }

    // A failure once the response has started cannot become an error body. An exception leaving the middleware would be
    // logged by the host (the developer exception page, Kestrel) and handed to its diagnostic listeners with its stack,
    // whose frames name source files (the symbols are embedded), whatever its message; so the middleware logs the failure
    // as its types and the trace id and aborts the request. With every category at Trace, no log entry, scope or
    // diagnostic event of the request carries a stack, a source path or the failure's text, and the client sees the
    // response fail rather than a truncated one it could take for complete.
    [Theory]
    [MemberData(nameof(StartedResponseFailures))]
    public async Task GivenDevelopmentAndEveryCategoryAtTrace_WhenAFailureFollowsTheStartOfTheResponse_ThenTheClientSeesItAbortedAndNothingTheHostRecordsCarriesAStack(
        string server, string failure)
    {
        await using WebFactory factory = TracingFactory("Development")
            .WithServices(services => services.AddSingleton<IStartupFilter>(new ResponseBodyInterceptor(async (_, body, buffer) =>
            {
                // Sends the headers and the first byte, so the response has started, then fails.
                await body.WriteAsync(buffer[..1]);
                await body.FlushAsync();
                throw Failure(failure);
            })));
        using HttpClient client = CreateClient(factory, server);
        var diagnostics = new DiagnosticEventRecorder();
        using IDisposable subscription = factory.Services.GetRequiredService<DiagnosticListener>().Subscribe(diagnostics);

        // The startup entries name the content root, a directory of the repository; only the request's entries matter.
        factory.Logs.Entries.Clear();
        Exception? clientFailure = await Record.ExceptionAsync(() => client.GetAsync("/health/live"));

        int finished = await factory.Logs.WaitForAsync(entry => entry.Category == Hosting && entry.EventId.Id == 2, 1, TimeSpan.FromSeconds(30));
        finished.ShouldBe(1);
        RecordedLogEntry logged = factory.Logs.Entries.Single(entry => entry.Category == Middleware && entry.Level == LogLevel.Error);
        logged.Exception.ShouldBeNull();
        logged.Message.ShouldStartWith(failure == Database
            ? "A database operation failed after the response started; trace id "
            : "Unhandled exception after the response started; trace id ");
        logged.Message.ShouldContain(failure == Database
            ? ". Exception types: Microsoft.Data.SqlClient.SqlException. Database error numbers: "
            : ". Exception types: System.InvalidOperationException, System.IO.IOException. Stack frames:");
        LeakingEntries(factory).ShouldBeEmpty();
        diagnostics.Exceptions.Select(received => $"{received.Event}: {received.Exception.GetType()}").ShouldBeEmpty();
        ShouldSeeAFailedResponse(clientFailure, server);
    }

    // The client goes away while the response is being written, and the failure that follows carries paths. No body can
    // reach the client; an exception leaving the middleware would reach the host's diagnostic listeners with its stack
    // (outside Development nothing catches it first), so the middleware ends the request without one.
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task GivenEveryCategoryAtTrace_WhenAFailureWithPathsFollowsAClientAbort_ThenNothingTheHostRecordsCarriesItOrAStack(string environment)
    {
        using var clientAbort = new CancellationTokenSource();
        await using WebFactory factory = TracingFactory(environment)
            .WithServices(services => services.AddSingleton<IStartupFilter>(new ResponseBodyInterceptor(async (context, _, _) =>
            {
                await AbortClientAsync(clientAbort.CancelAsync, context.RequestAborted);
                throw Failure(Unhandled);
            })));
        using HttpClient client = factory.CreateClient();
        var diagnostics = new DiagnosticEventRecorder();
        using IDisposable subscription = factory.Services.GetRequiredService<DiagnosticListener>().Subscribe(diagnostics);

        factory.Logs.Entries.Clear();
        await Should.ThrowAsync<OperationCanceledException>(() => client.GetAsync("/health/live", clientAbort.Token));

        int finished = await factory.Logs.WaitForAsync(entry => entry.Category == Hosting && entry.EventId.Id == 2, 1, TimeSpan.FromSeconds(30));
        finished.ShouldBe(1);
        LeakingEntries(factory).ShouldBeEmpty();
        diagnostics.Exceptions.Select(received => $"{received.Event}: {received.Exception.GetType()}").ShouldBeEmpty();
        // Recorded as a client-closed request, not as the success the server would otherwise report for it.
        factory.Logs.Entries.Single(entry => entry.Category == Hosting && entry.EventId.Id == 2).StateValue("StatusCode").ShouldBe("499");
        RecordedLogEntry logged = factory.Logs.Entries.Single(entry => entry.Category == Middleware);
        logged.Level.ShouldBe(LogLevel.Debug);
        logged.Exception.ShouldBeNull();
        logged.Message.ShouldStartWith("The request was aborted during a failure; trace id ");
        logged.Message.ShouldEndWith(". Exception types: System.InvalidOperationException, System.IO.IOException.");
    }

    // A failure before the response has started gets an error body, but writing it can fail too (the body stream fails,
    // the connection drops mid-write), with paths in its message. That write failure leaving the middleware would be
    // logged by the host and handed to its diagnostic listeners with its stack, as any other; so the middleware logs it as
    // its types, the trace id and its frames, and aborts the request. With every category at Trace, nothing the host
    // records carries a stack, a source path or either failure's text, and the client sees the response fail.
    [Theory]
    [MemberData(nameof(ErrorBodyWriteFailures))]
    public async Task GivenEveryCategoryAtTrace_WhenWritingTheErrorBodyFails_ThenTheClientSeesItAbortedAndNothingTheHostRecordsCarriesItOrAStack(
        string environment, string server, string failure)
    {
        int writes = 0;
        await using WebFactory factory = TracingFactory(environment)
            .WithServices(services => services.AddSingleton<IStartupFilter>(new ResponseBodyInterceptor((_, _, _) =>
            {
                // The endpoint's first write fails before anything is sent; every later one (the error body) fails as well.
                throw Interlocked.Increment(ref writes) == 1
                    ? Failure(failure)
                    : new IOException(@"Could not write C:\Secret\Zq7Path\write.txt.");
            })));
        using HttpClient client = CreateClient(factory, server);
        var diagnostics = new DiagnosticEventRecorder();
        using IDisposable subscription = factory.Services.GetRequiredService<DiagnosticListener>().Subscribe(diagnostics);

        factory.Logs.Entries.Clear();
        Exception? clientFailure = await Record.ExceptionAsync(async () =>
        {
            using HttpResponseMessage response = await client.GetAsync("/health/live");
            await response.Content.ReadAsStringAsync();
        });

        int finished = await factory.Logs.WaitForAsync(entry => entry.Category == Hosting && entry.EventId.Id == 2, 1, TimeSpan.FromSeconds(30));
        finished.ShouldBe(1);
        LeakingEntries(factory).ShouldBeEmpty();
        diagnostics.Exceptions.Select(received => $"{received.Event}: {received.Exception.GetType()}").ShouldBeEmpty();
        RecordedLogEntry[] logged = [.. factory.Logs.Entries.Where(entry => entry.Category == Middleware && entry.Level == LogLevel.Error)];
        logged.Select(entry => entry.Exception).ShouldAllBe(exception => exception == null);
        logged.Length.ShouldBe(2);
        logged[0].Message.ShouldStartWith(failure == Database ? "A database operation failed; trace id " : "Unhandled exception; trace id ");
        logged[1].Message.ShouldStartWith("Writing the error response failed; trace id ");
        logged[1].Message.ShouldContain(". Exception types: System.IO.IOException. Stack frames:");
        ShouldSeeAFailedResponse(clientFailure, server);
    }

    // Aborts the request from the client side, waits until the server sees it on the request's token, then fails.
    private static async Task<AqlExecutionResult> FailAfterClientAbortAsync(Func<Task> abortClient, CancellationToken requestAborted)
    {
        await AbortClientAsync(abortClient, requestAborted);

        throw Failure(Unhandled);
    }

    // Aborts the request from the client side and waits until the server sees it on the request's token.
    private static async Task AbortClientAsync(Func<Task> abortClient, CancellationToken requestAborted)
    {
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration = requestAborted.Register(() => aborted.TrySetResult());
        await abortClient();
        await aborted.Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
    }

    private static Exception Failure(string kind) =>
        kind == Database
            ? SqlFailures.Create("Login failed for user 'Zq7User'.", 18456)
            : new InvalidOperationException(
                @"Could not read C:\Secret\Zq7Path\patient.json for the request.",
                new IOException("Could not open /srv/Zq7Inner/opt.xml."));

    private static WebFactory TracingFactory(string environment) =>
        new WebFactory()
            .WithSetting("environment", environment)
            .WithSetting("Logging:LogLevel:Default", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore.Hosting", "Trace")
            .WithSetting($"Logging:LogLevel:{Hosting}", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore.Diagnostics", "Trace")
            .WithSetting("Logging:LogLevel:Microsoft.AspNetCore.Server.Kestrel", "Trace");

    // The test server, or Kestrel on a dynamic loopback port speaking only the given protocol (HTTP/2 without TLS, so the
    // client uses it with prior knowledge).
    private static HttpClient CreateClient(WebFactory factory, string server)
    {
        if (server == TestServer)
        {
            return factory.CreateClient();
        }

        bool http2 = server == KestrelHttp2;
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = http2 ? HttpProtocols.Http2 : HttpProtocols.Http1));
        factory.StartServer();
        string address = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        return new HttpClient
        {
            BaseAddress = new Uri(address),
            DefaultRequestVersion = http2 ? HttpVersion.Version20 : HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
    }

    // A response cut short must not look complete. Kestrel ends an aborted HTTP/1.1 response by resetting the connection
    // (an RST before the last chunk) and an HTTP/2 one by resetting the stream with INTERNAL_ERROR (0x2); the test server
    // fails the response stream.
    private static void ShouldSeeAFailedResponse(Exception? failure, string server)
    {
        failure.ShouldNotBeNull();
        Exception[] chain = [.. WebFactory.Flatten(failure)];
        string described = string.Join(" <- ", chain.Select(exception => $"{exception.GetType()}: {exception.Message}"));
        if (server == KestrelHttp1)
        {
            chain.OfType<SocketException>().Select(exception => exception.SocketErrorCode).ShouldContain(SocketError.ConnectionReset, described);
        }
        else if (server == KestrelHttp2)
        {
            chain.OfType<HttpProtocolException>().Select(exception => exception.ErrorCode).ShouldContain(0x2, described);
        }
    }

    // Entries and scopes carrying the failure's text, a stack frame's source location or the repository's path.
    private static string[] LeakingEntries(WebFactory factory)
    {
        string[] markers = [Secret, ".cs:line", "OpenEhrExceptionMiddleware.cs", RepositoryRoot()];
        bool Leaks(string? text) => text is not null && markers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));

        return
        [
            .. factory.Logs.Entries.Where(entry => entry.Texts.Any(Leaks)).Select(entry => $"{entry.Category} event {entry.EventId.Id}: {entry.Message}"),
            .. factory.Logs.Scopes.Where(Leaks),
        ];
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "All.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The tests run outside the repository.");
    }

    // The body is the generic 500 every unexpected failure gets; its message ends with the trace id the log names.
    private static async Task<string> TraceIdAsync(HttpResponseMessage response)
    {
        const string Prefix = "An unexpected error occurred. Trace id: ";
        string body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain(Secret);
        using JsonDocument document = JsonDocument.Parse(body);
        string message = document.RootElement.GetProperty("message").GetString()!;
        message.ShouldStartWith(Prefix);

        return message[Prefix.Length..];
    }
}
