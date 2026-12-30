// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>Query strings carry patient and query data, so no setting may turn off their redaction in traces.</summary>
public sealed class TraceRedactionTests
{
    [Theory]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION", "true")]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION", "True")]
    [InlineData("DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION", "true")]
    [InlineData("DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION", "1")]
    public async Task GivenASettingThatTurnsOffUrlRedaction_WhenTheHostStarts_ThenItRefusesAndNamesTheSetting(string key, string value)
    {
        await using WebFactory factory = new WebFactory().WithAppSetting(key, value);

        factory.StartupFailure().ShouldContain($"InvalidOperationException: {key} must not be set: it turns off the redaction of query values in traces, which carry patient data.");
    }

    [Theory]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION")]
    [InlineData("OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION")]
    [InlineData("DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION")]
    public async Task GivenASettingThatKeepsUrlRedactionOn_WhenTheHostStarts_ThenItServes(string key)
    {
        await using WebFactory factory = new WebFactory().WithAppSetting(key, "false");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        ((int)response.StatusCode).ShouldBe(200);
    }
}
