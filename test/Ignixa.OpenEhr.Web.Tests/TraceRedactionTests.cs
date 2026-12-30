// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>Query strings carry patient and query data, so no setting may turn off their redaction in traces.</summary>
public sealed class TraceRedactionTests
{
    [Theory]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION", "true")]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION", "True")]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION", " true\0")]
    public async Task GivenASettingThatTurnsOffUrlRedaction_WhenTheHostStarts_ThenItRefusesAndNamesTheSetting(string key, string value)
    {
        await using WebFactory factory = new WebFactory().WithAppSetting(key, value);

        factory.StartupFailure().ShouldContain($"InvalidOperationException: {key} must not be set: it turns off the redaction of query values in traces, which carry patient data.");
    }

    [Theory]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION")]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION")]
    public async Task GivenASettingThatKeepsUrlRedactionOn_WhenTheHostStarts_ThenItServes(string key)
    {
        await using WebFactory factory = new WebFactory().WithAppSetting(key, "false");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        ((int)response.StatusCode).ShouldBe(200);
    }

    // The child process is the server with the runtime configuration it ships with. StartupHook sends the request before
    // the entry point runs, because .NET reads the setting once, at the process's first request.
    [Fact]
    public async Task GivenTheVariableThatTurnsOffTheHttpClientsRedaction_WhenARequestIsSent_ThenItsSpanCarriesNoQueryValue()
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", [typeof(Program).Assembly.Location])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(StartupHook).Assembly.Location;
        start.Environment["DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION"] = "true";
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        ProcessTextOutput child = await Process.RunAndCaptureTextAsync(start, timeout.Token);

        child.StandardOutput.ShouldContain("url.full, http://127.0.0.1:1/ehr?*", customMessage: child.StandardError);
        child.StandardOutput.ShouldNotContain("Zq7Subject");
    }
}
