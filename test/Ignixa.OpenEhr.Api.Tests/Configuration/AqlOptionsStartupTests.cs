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

/// <summary><c>OpenEhr:Api:Aql</c> is read setting by setting and validated when the host starts.</summary>
public sealed class AqlOptionsStartupTests
{
    [Fact]
    public async Task GivenNoAqlSettings_WhenHostStarts_ThenAqlIsDisabledWithTheDefaultBounds()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();

        OpenEhrAqlOptions options = factory.Services.GetRequiredService<IOptions<OpenEhrAqlOptions>>().Value;

        options.Enabled.ShouldBeFalse();
        options.MaxQueryLength.ShouldBe(16_384);
        options.MaxQueryParameters.ShouldBe(64);
        options.MaxQueryParameterValueLength.ShouldBe(4_096);
    }

    [Fact]
    public async Task GivenEverySetting_WhenHostStarts_ThenEachIsBoundCaseInsensitively()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:enabled", "TRUE")
            .WithSetting("OpenEhr:Api:Aql:MaxQueryLength", "100")
            .WithSetting("OpenEhr:Api:Aql:maxqueryparameters", "0")
            .WithSetting("OpenEhr:Api:Aql:MaxQueryParameterValueLength", "7");

        OpenEhrAqlOptions options = factory.Services.GetRequiredService<IOptions<OpenEhrAqlOptions>>().Value;

        options.Enabled.ShouldBeTrue();
        options.MaxQueryLength.ShouldBe(100);
        options.MaxQueryParameters.ShouldBe(0);
        options.MaxQueryParameterValueLength.ShouldBe(7);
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
    public void GivenEnabledThatIsNotABoolean_WhenHostStarts_ThenFailsNamingTheSettingButNotTheValue(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Aql:Enabled", value);

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:Aql:Enabled must be true or false.");
        message.ShouldNotContain("Zq7Secret");
    }

    [Theory]
    [InlineData("MaxQueryLength", "abc")]
    [InlineData("MaxQueryLength", "1.5")]
    [InlineData("MaxQueryParameters", "2147483648")]
    [InlineData("MaxQueryParameterValueLength", "Zq7Secret")]
    [InlineData("MaxQueryLength", "64\0")]
    [InlineData("MaxQueryParameters", "2\0\0")]
    [InlineData("MaxQueryParameterValueLength", "-\0")]
    public void GivenALimitThatIsNotAnInteger_WhenHostStarts_ThenFailsNamingTheSettingButNotTheValue(string setting, string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting($"OpenEhr:Api:Aql:{setting}", value);

        string message = StartupFailure(factory);

        message.ShouldContain($"OpenEhr:Api:Aql:{setting} must be an integer.");
        message.ShouldNotContain("Zq7Secret");
    }

    [Theory]
    [InlineData("MaxQueryLength", "0", "between 1 and 1048576")]
    [InlineData("MaxQueryLength", "1048577", "between 1 and 1048576")]
    [InlineData("MaxQueryParameters", "-1", "between 0 and 1024")]
    [InlineData("MaxQueryParameters", "1025", "between 0 and 1024")]
    [InlineData("MaxQueryParameterValueLength", "0", "between 1 and 1048576")]
    [InlineData("MaxQueryParameterValueLength", "1048577", "between 1 and 1048576")]
    public void GivenALimitOutOfRange_WhenHostStarts_ThenFailsNamingTheSettingAndItsRange(string setting, string value, string range)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting($"OpenEhr:Api:Aql:{setting}", value);

        string message = StartupFailure(factory);

        message.ShouldContain($"OpenEhr:Api:Aql:{setting} must be {range}.");
    }

    [Theory]
    [InlineData("MaxQueryLength", "1")]
    [InlineData("MaxQueryLength", "+1")]
    [InlineData("MaxQueryLength", "1048576")]
    [InlineData("MaxQueryParameters", "0")]
    [InlineData("MaxQueryParameters", "1024")]
    [InlineData("MaxQueryParameterValueLength", "1")]
    [InlineData("MaxQueryParameterValueLength", "1048576")]
    public async Task GivenALimitAtItsRangeEnds_WhenHostStarts_ThenStarts(string setting, string value)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting($"OpenEhr:Api:Aql:{setting}", value);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void GivenAnUnknownAqlSetting_WhenHostStarts_ThenFailsNamingTheKey()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Aql:Enable", "true");

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:Aql:Enable is not a setting of OpenEhr:Api:Aql.");
    }

    [Fact]
    public void GivenChildKeysUnderASingleValuedSetting_WhenHostStarts_ThenFailsNamingTheSetting()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:MaxQueryLength", "100")
            .WithSetting("OpenEhr:Api:Aql:MaxQueryLength:X", "y");

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:Aql:MaxQueryLength must be an integer.");
    }

    // A value on the section itself (OpenEhr__Api__Aql=true, say) would be ignored and leave AQL disabled; an empty one
    // is no section, as WebApplicationFactory passes every parent section of its settings with one.
    [Theory]
    [InlineData("true")]
    [InlineData("Zq7Secret")]
    public void GivenTheAqlSectionAsANonEmptyValue_WhenHostStarts_ThenFailsNamingTheSectionButNotTheValue(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Aql", value);

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:Aql must be a section of settings.");
        message.ShouldNotContain("Zq7Secret");
    }

    [Fact]
    public async Task GivenTheAqlSectionAsAnEmptyValue_WhenHostStarts_ThenStarts()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Aql", string.Empty);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void GivenSeveralBadAqlSettings_WhenHostStarts_ThenTheFailureNamesEach()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:Enabled", "maybe")
            .WithSetting("OpenEhr:Api:Aql:Other", "1");

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:Aql:Enabled must be true or false.");
        message.ShouldContain("OpenEhr:Api:Aql:Other is not a setting of OpenEhr:Api:Aql.");
    }
}
