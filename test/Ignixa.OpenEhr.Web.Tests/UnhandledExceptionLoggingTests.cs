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
// id and the stack frames as method signatures, and no exception object.
public sealed class UnhandledExceptionLoggingTests
{
    private const string Secret = "Zq7";
    private const string Middleware = "Ignixa.OpenEhr.Api.Errors.OpenEhrExceptionMiddleware";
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
            .WithContainer(container => container.RegisterInstance(executor).As<IAqlExecutor>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync($"/openehr/v1/query/aql?q={Uri.EscapeDataString(Query)}");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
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
