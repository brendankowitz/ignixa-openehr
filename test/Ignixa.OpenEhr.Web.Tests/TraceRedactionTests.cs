// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>Query strings carry patient and query data, so no setting may turn off their redaction in traces.</summary>
public sealed class TraceRedactionTests
{
    // On .NET 11 the instrumentation's own setting has no visible effect on the span, so the value it would read is checked.
    [Fact]
    public async Task GivenTheSettingThatTurnsOffTheClientInstrumentationsRedaction_WhenTheHostStarts_ThenItIsOverridden()
    {
        const string Setting = "OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION";
        await using WebFactory factory = new WebFactory().WithAppSetting(Setting, "true");

        factory.Services.GetRequiredService<IConfiguration>()[Setting].ShouldBe("false");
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
