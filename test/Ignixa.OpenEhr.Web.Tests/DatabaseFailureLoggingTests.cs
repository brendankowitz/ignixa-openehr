// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.Common;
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

// A database failure while a request runs (a bad login, a lost server) surfaces from the SQL Server store or executor as
// a DbException whose message can name the login, the database or the server. The host answers the generic 500 and logs
// a fixed line with the exception types and the provider's error numbers; the message reaches no log entry.
public sealed class DatabaseFailureLoggingTests
{
    private const string User = "kiteZq7user";
    private const string Database = "ZqDbSecret";
    private const string ProviderMessage = $"Cannot open database \"{Database}\" requested by the login. Login failed for user '{User}'.";
    private const string Query = "SELECT e/ehr_id/value AS id FROM EHR e";

    public static TheoryData<Func<Exception>, string, string> Failures => new()
    {
        {
            () => new ProviderException(ProviderMessage, 18456, new InvalidOperationException(ProviderMessage)),
            $"{typeof(ProviderException).FullName}, System.InvalidOperationException",
            "18456"
        },
        {
            () => SqlFailures.Create(ProviderMessage, 18456, 4060),
            "Microsoft.Data.SqlClient.SqlException",
            "18456, 4060"
        },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task GivenTheSqlServerStore_WhenADatabaseFailureEscapesARequest_ThenTheGeneric500AndNoLogEntryCarriesItsText(
        Func<Exception> failure, string exceptionTypes, string errorNumbers)
    {
        IAqlExecutor executor = Substitute.For<IAqlExecutor>();
        executor.ExecuteAsync(
                Arg.Any<TenantId>(),
                Arg.Any<AqlQuery>(),
                Arg.Any<IReadOnlyDictionary<string, object?>>(),
                Arg.Any<int?>(),
                Arg.Any<int?>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<AqlExecutionResult>(failure()));
        await using WebFactory factory = new WebFactory()
            .WithSetting("environment", "Development")
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting(
                "OpenEhr:Storage:SqlServer:ConnectionString",
                "Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;User ID=openehr;Password=p;Encrypt=True;Connect Timeout=1")
            .WithContainer(container => container.RegisterInstance(executor).As<IAqlExecutor>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync($"/openehr/v1/query/aql?q={Uri.EscapeDataString(Query)}");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        string traceId = await TraceIdAsync(response);
        string logged = string.Join(Environment.NewLine, factory.Logs.Entries.Select(entry => $"{entry.Message} {entry.Exception}"));
        logged.ShouldNotContain(User, Case.Insensitive);
        logged.ShouldNotContain(Database, Case.Insensitive);
        logged.ShouldNotContain(SqlFailures.Server, Case.Insensitive);
        factory.Logs.Entries.ShouldContain(entry =>
            entry.Category == "Ignixa.OpenEhr.Api.Errors.OpenEhrExceptionMiddleware"
            && entry.Level == LogLevel.Error
            && entry.Exception == null
            && entry.Message == $"A database operation failed; trace id {traceId}. Exception types: {exceptionTypes}. Database error numbers: {errorNumbers}.");
    }

    // The body is the generic 500 every unexpected failure gets; its message ends with the trace id the log names.
    private static async Task<string> TraceIdAsync(HttpResponseMessage response)
    {
        const string Prefix = "An unexpected error occurred. Trace id: ";
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string message = body.RootElement.GetProperty("message").GetString()!;
        message.ShouldStartWith(Prefix);
        body.RootElement.GetProperty("code").GetInt32().ShouldBe(500);
        body.RootElement.GetProperty("errors").GetArrayLength().ShouldBe(0);

        return message[Prefix.Length..];
    }

    private sealed class ProviderException(string message, int errorCode, Exception inner) : DbException(message, inner)
    {
        public override int ErrorCode => errorCode;
    }
}
