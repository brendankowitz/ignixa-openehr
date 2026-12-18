// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Ignixa.OpenEhr.Api.Tests.Configuration.StartupValidationTests;

namespace Ignixa.OpenEhr.Api.Tests.Configuration;

/// <summary><c>OpenEhr:Api:CanonicalXmlNamespace</c> is read strictly and validated when the host starts.</summary>
public sealed class CanonicalXmlOptionsStartupTests
{
    private const string Setting = "OpenEhr:Api:CanonicalXmlNamespace";

    [Fact]
    public async Task GivenNoCanonicalXmlNamespace_WhenHostStarts_ThenItIsV2()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();

        Options(factory).CanonicalXmlNamespace.ShouldBe(OpenEhrXmlNamespace.V2);
    }

    [Theory]
    [InlineData("V1", OpenEhrXmlNamespace.V1)]
    [InlineData("v1", OpenEhrXmlNamespace.V1)]
    [InlineData("V2", OpenEhrXmlNamespace.V2)]
    [InlineData("v2", OpenEhrXmlNamespace.V2)]
    public async Task GivenACanonicalXmlNamespace_WhenHostStarts_ThenItIsBoundCaseInsensitively(string value, OpenEhrXmlNamespace expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting(Setting, value);

        Options(factory).CanonicalXmlNamespace.ShouldBe(expected);
    }

    // Enum.TryParse would also take numbers, names joined by commas and surrounding whitespace.
    [Theory]
    [InlineData("")]
    [InlineData("V3")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("V1,V2")]
    [InlineData(" V1")]
    [InlineData("V1 ")]
    [InlineData("http://schemas.openehr.org/v1")]
    [InlineData("Zq7Secret")]
    public void GivenACanonicalXmlNamespaceThatIsNotV1OrV2_WhenHostStarts_ThenFailsNamingTheSettingButNotTheValue(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting(Setting, value);

        string message = StartupFailure(factory);

        message.ShouldContain($"{Setting} must be V1 or V2.");
        message.ShouldNotContain("Zq7Secret");
    }

    [Fact]
    public void GivenChildKeysUnderCanonicalXmlNamespace_WhenHostStarts_ThenFailsNamingTheSetting()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting(Setting, "V1")
            .WithSetting($"{Setting}:X", "y");

        string message = StartupFailure(factory);

        message.ShouldContain($"{Setting} must be V1 or V2.");
    }

    private static OpenEhrCanonicalXmlOptions Options(OpenEhrFactory factory) =>
        factory.Services.GetRequiredService<IOptions<OpenEhrCanonicalXmlOptions>>().Value;
}
