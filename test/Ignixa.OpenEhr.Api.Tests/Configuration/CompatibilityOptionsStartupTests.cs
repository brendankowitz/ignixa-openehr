// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Ignixa.OpenEhr.Api.Tests.Configuration.StartupValidationTests;

namespace Ignixa.OpenEhr.Api.Tests.Configuration;

/// <summary><c>OpenEhr:Api:Compatibility</c> is read setting by setting and validated when the host starts.</summary>
public sealed class CompatibilityOptionsStartupTests
{
    private const string Setting = "OpenEhr:Api:Compatibility:EmbedEhrStatusInEhr";

    [Fact]
    public async Task GivenNoCompatibilitySettings_WhenHostStarts_ThenEhrStatusIsNotEmbedded()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();

        Options(factory).EmbedEhrStatusInEhr.ShouldBeFalse();
    }

    [Theory]
    [InlineData(Setting, "TRUE", true)]
    [InlineData(Setting, "true", true)]
    [InlineData("OpenEhr:Api:Compatibility:embedehrstatusinehr", "True", true)]
    [InlineData(Setting, "false", false)]
    [InlineData(Setting, "FALSE", false)]
    public async Task GivenEmbedEhrStatusInEhrAsABoolean_WhenHostStarts_ThenItIsBoundCaseInsensitively(string key, string value, bool expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting(key, value);

        Options(factory).EmbedEhrStatusInEhr.ShouldBe(expected);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("1")]
    [InlineData("Zq7Secret")]
    [InlineData(" true")]
    [InlineData("true ")]
    [InlineData("true\0")]
    [InlineData("false\0")]
    [InlineData("\tfalse")]
    public void GivenEmbedEhrStatusInEhrThatIsNotABoolean_WhenHostStarts_ThenFailsNamingTheSettingButNotTheValue(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting(Setting, value);

        string message = StartupFailure(factory);

        message.ShouldContain($"{Setting} must be true or false.");
        message.ShouldNotContain("Zq7Secret");
    }

    [Fact]
    public void GivenChildKeysUnderEmbedEhrStatusInEhr_WhenHostStarts_ThenFailsNamingTheSetting()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting(Setting, "true")
            .WithSetting($"{Setting}:X", "y");

        string message = StartupFailure(factory);

        message.ShouldContain($"{Setting} must be true or false.");
    }

    [Fact]
    public void GivenAnUnknownCompatibilitySetting_WhenHostStarts_ThenFailsNamingTheKey()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Compatibility:EmbedEhrStatus", "true");

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:Compatibility:EmbedEhrStatus is not a setting of OpenEhr:Api:Compatibility.");
    }

    // A value on the section itself (OpenEhr__Api__Compatibility=true, say) would be ignored and leave every setting off;
    // an empty one is no section, as WebApplicationFactory passes every parent section of its settings with one.
    [Theory]
    [InlineData("true")]
    [InlineData("Zq7Secret")]
    public void GivenTheCompatibilitySectionAsANonEmptyValue_WhenHostStarts_ThenFailsNamingTheSectionButNotTheValue(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Compatibility", value);

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:Compatibility must be a section of settings.");
        message.ShouldNotContain("Zq7Secret");
    }

    [Fact]
    public async Task GivenTheCompatibilitySectionAsAnEmptyValue_WhenHostStarts_ThenStarts()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Compatibility", string.Empty);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void GivenSeveralBadCompatibilitySettings_WhenHostStarts_ThenTheFailureNamesEach()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting(Setting, "maybe")
            .WithSetting("OpenEhr:Api:Compatibility:Other", "1");

        string message = StartupFailure(factory);

        message.ShouldContain($"{Setting} must be true or false.");
        message.ShouldContain("OpenEhr:Api:Compatibility:Other is not a setting of OpenEhr:Api:Compatibility.");
    }

    private static OpenEhrCompatibilityOptions Options(OpenEhrFactory factory) =>
        factory.Services.GetRequiredService<IOptions<OpenEhrCompatibilityOptions>>().Value;
}
