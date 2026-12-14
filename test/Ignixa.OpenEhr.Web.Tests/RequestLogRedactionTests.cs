// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

// Query strings carry patient and query data (GET /ehr?subject_id=, /query/aql's q, its parameters and ehr_id). No
// logging configuration may let a framework log event write them: with every category at Trace, the request-start and
// request-finish events of Microsoft.AspNetCore.Hosting.Diagnostics keep their place and shape with the query replaced,
// and Kestrel's protocol-error events lose the request data they quote. Every entry is checked in full: its message,
// the exception text and every structured state value, which is what a structured exporter such as OpenTelemetry's
// records, and every scope.
public sealed class RequestLogRedactionTests
{
    private const string Hosting = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private const string KestrelBadRequests = "Microsoft.AspNetCore.Server.Kestrel.BadRequests";
    private const string SecretQ = "Zq7SecretQ";
    private const string SecretP = "Zq7SecretP";
    private const string SecretSubject = "Zq7SecretSubject";
    private const string SecretNamespace = "Zq7SecretNs";
    private const string EhrId = "6f0c3e1a-9b2d-4c7e-8a15-3d9f27b4c860";
    private const string Query = $"SELECT e/ehr_id/value AS id FROM EHR e WHERE e/ehr_id/value = '{SecretQ}' AND e/ehr_id/value = $p";

    private static readonly string[] Secrets = [SecretQ, SecretP, SecretSubject, SecretNamespace, EhrId, EhrId.Replace("-", string.Empty, StringComparison.Ordinal)];

    // The hosting "request finished" event is written as the request context is disposed, which can be after the client
    // has its response; tests wait for it (bounded) rather than read the log too early.
    private static readonly TimeSpan LogWait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task GivenEveryCategoryAtTrace_WhenRequestsCarryPatientDataInTheirQueryStrings_ThenNoLogEntryOrScopeCarriesIt()
    {
        await using WebFactory factory = TraceEverywhere();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage aqlGet = await client.GetAsync($"/openehr/v1/query/aql?q={Uri.EscapeDataString(Query)}&p={SecretP}");
        using StringContent body = new("""{"q":"SELECT e/ehr_id/value AS id FROM EHR e"}""", Encoding.UTF8, "application/json");
        using HttpResponseMessage aqlPost = await client.PostAsync($"/openehr/v1/query/aql?ehr_id={EhrId}", body);
        using HttpResponseMessage ehr = await client.GetAsync($"/openehr/v1/ehr?subject_id={SecretSubject}&subject_namespace={SecretNamespace}");

        (await factory.Logs.WaitForAsync(IsHostingEvent(1), 3, LogWait)).ShouldBe(3);
        (await factory.Logs.WaitForAsync(IsHostingEvent(2), 3, LogWait)).ShouldBe(3);
        ShouldCarryNoSecret(factory.Logs);
    }

    [Fact]
    public async Task GivenEveryCategoryAtTrace_WhenARequestHasAQueryString_ThenItsStartAndFinishEventsAreLoggedWithTheQueryRedacted()
    {
        await using WebFactory factory = TraceEverywhere();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync($"/openehr/v1/ehr?subject_id={SecretSubject}&subject_namespace={SecretNamespace}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        RecordedLogEntry starting = factory.Logs.Entries.Single(entry => entry.Category == Hosting && entry.EventId.Id == 1);
        starting.Level.ShouldBe(LogLevel.Information);
        starting.Message.ShouldBe("Request starting HTTP/1.1 GET http://localhost/openehr/v1/ehr?[redacted] - (null) (null)");
        starting.StateValue("Path").ShouldBe("/openehr/v1/ehr");
        starting.StateValue("QueryString").ShouldBe("?[redacted]");
        starting.StateValue("{OriginalFormat}").ShouldBe(
            "Request starting {Protocol} {Method} {Scheme}://{Host}{PathBase}{Path}{QueryString} - {ContentType} {ContentLength}");
        (await factory.Logs.WaitForAsync(IsHostingEvent(2), 1, LogWait)).ShouldBe(1);
        RecordedLogEntry finished = factory.Logs.Entries.Single(entry => entry.Category == Hosting && entry.EventId.Id == 2);
        finished.Level.ShouldBe(LogLevel.Information);
        finished.Message.ShouldStartWith("Request finished HTTP/1.1 GET http://localhost/openehr/v1/ehr?[redacted] - 404 ");
        finished.StateValue("QueryString").ShouldBe("?[redacted]");
        finished.StateValue("StatusCode").ShouldBe("404");
    }

    [Fact]
    public async Task GivenEveryCategoryAtTrace_WhenARequestHasNoQueryString_ThenItsStartEventIsLoggedUnchanged()
    {
        await using WebFactory factory = TraceEverywhere();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        RecordedLogEntry starting = factory.Logs.Entries.Single(entry => entry.Category == Hosting && entry.EventId.Id == 1);
        starting.Message.ShouldBe("Request starting HTTP/1.1 GET http://localhost/health/live - - -");
        starting.StateValue("QueryString").ShouldBe(string.Empty);
    }

    [Fact]
    public async Task GivenEveryCategoryAtTraceOnKestrel_WhenARequestLineWithPatientDataInItsQueryIsRejected_ThenNoLogEntryCarriesIt()
    {
        await using WebFactory factory = TraceEverywhere();
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        factory.StartServer();
        Uri address = new(factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());

        string response = await SendRawAsync(address, $"GET /openehr/v1/ehr?subject_id={SecretSubject}\0 HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");

        response.ShouldStartWith("HTTP/1.1 400 Bad Request");
        RecordedLogEntry badRequest = factory.Logs.Entries.Single(entry => entry.Category == KestrelBadRequests && entry.EventId.Id == 17);
        badRequest.Message.ShouldEndWith(" bad request data: \"Invalid request line: '[redacted]'\"");
        badRequest.Exception.ShouldBeNull();
        ShouldCarryNoSecret(factory.Logs);
    }

    private static Func<RecordedLogEntry, bool> IsHostingEvent(int id) =>
        entry => entry.Category == Hosting && entry.EventId.Id == id;

    private static WebFactory TraceEverywhere() => new WebFactory()
        .WithSetting("environment", "Development")
        .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
        .WithSetting("OpenEhr:Api:Aql:Enabled", "true")
        .WithSetting("Logging:LogLevel:Default", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.AspNetCore.Hosting", "Trace")
        .WithSetting($"Logging:LogLevel:{Hosting}", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.AspNetCore.Server.Kestrel", "Trace")
        .WithSetting($"Logging:LogLevel:{KestrelBadRequests}", "Trace");

    private static void ShouldCarryNoSecret(RecordingLoggerProvider logs)
    {
        string[] leaks =
        [
            .. from entry in logs.Entries
               from secret in Secrets
               where entry.Texts.Any(text => text.Contains(secret, StringComparison.OrdinalIgnoreCase))
               select $"{entry.Category} event {entry.EventId.Id} carries {secret}",
            .. from scope in logs.Scopes
               from secret in Secrets
               where scope.Contains(secret, StringComparison.OrdinalIgnoreCase)
               select $"a scope carries {secret}",
        ];

        leaks.ShouldBeEmpty();
    }

    // Kestrel answers a request line it cannot parse with 400 and closes the connection, so the answer is read to its end;
    // the timeout turns a request Kestrel unexpectedly accepted into a failure rather than a hang.
    private static async Task<string> SendRawAsync(Uri address, string request)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        using TcpClient tcp = new();
        await tcp.ConnectAsync(address.Host, address.Port, timeout.Token);
        await using NetworkStream stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), timeout.Token);
        using StreamReader reader = new(stream, Encoding.ASCII);

        return await reader.ReadToEndAsync(timeout.Token);
    }
}
