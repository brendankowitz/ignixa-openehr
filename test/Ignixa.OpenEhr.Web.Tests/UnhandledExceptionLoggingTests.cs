// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Ignixa.OpenEhr.Web.Tests;

// An unexpected failure's messages, and its inner exceptions', can carry file-system paths and request data. With every
// category at Trace, no log entry or scope of the host carries them: the middleware logs the exception types, the trace
// id and the stack frames as method signatures, and no exception object; after a client abort it lets the failure leave
// as a plain cancellation, which is all the host can log.
public sealed class UnhandledExceptionLoggingTests
{
    private const string Secret = "Zq7";
    private const string Middleware = "Ignixa.OpenEhr.Api.Errors.OpenEhrExceptionMiddleware";
    private const string Hosting = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private const string Query = "SELECT e/ehr_id/value AS id FROM EHR e";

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
    // so the middleware lets the failure leave as a cancellation of the request without it: with every category at Trace,
    // nothing the host logs about the aborted request (the developer exception page, hosting diagnostics) carries them.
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

    // Aborts the request from the client side, waits until the server sees it on the request's token, then fails.
    private static async Task<AqlExecutionResult> FailAfterClientAbortAsync(Func<Task> abortClient, CancellationToken requestAborted)
    {
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration = requestAborted.Register(() => aborted.TrySetResult());
        await abortClient();
        await aborted.Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);

        throw new InvalidOperationException(
            @"Could not read C:\Secret\Zq7Path\patient.json for the request.",
            new IOException("Could not open /srv/Zq7Inner/opt.xml."));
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
