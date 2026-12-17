// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

public class WebTemplateOptionsTests
{
    [Fact]
    public void GivenNoSettings_WhenOptionsCreated_ThenDefaultsAreTheDocumentedLimits()
    {
        var options = new WebTemplateOptions();

        options.MaxDepth.ShouldBe(128);
        options.MaxNodes.ShouldBe(100_000);
        options.MaxWorkUnits.ShouldBe(2_000_000);
        options.MaxTextCharacters.ShouldBe(33_554_432L);
        options.MaxReferenceHops.ShouldBe(32);
        options.OpenEhrTermRubrics.ShouldBeNull();
        options.DefaultLanguage.ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenNonPositiveLimit_WhenSet_ThenItIsRejected(int value)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxDepth = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxNodes = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxWorkUnits = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxTextCharacters = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxReferenceHops = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateJsonOptions { MaxOutputBytes = value });
    }

    [Fact]
    public void GivenDepthAboveTheCap_WhenSet_ThenItIsRejected()
    {
        new WebTemplateOptions { MaxDepth = 256 }.MaxDepth.ShouldBe(256);
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxDepth = 257 });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxDepth = int.MaxValue });
    }

    [Fact]
    public void GivenReferenceHopsAboveTheResolverCap_WhenSet_ThenItIsRejected()
    {
        new WebTemplateOptions { MaxReferenceHops = 32 }.MaxReferenceHops.ShouldBe(32);
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxReferenceHops = 33 });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxReferenceHops = int.MaxValue });
    }

    [Fact]
    public void GivenPositiveLimits_WhenSet_ThenTheyAreKept()
    {
        var options = new WebTemplateOptions { MaxDepth = 1, MaxNodes = 2, MaxWorkUnits = 3, MaxTextCharacters = 4, MaxReferenceHops = 5, DefaultLanguage = "de" };

        (options.MaxDepth, options.MaxNodes, options.MaxWorkUnits, options.MaxTextCharacters, options.MaxReferenceHops, options.DefaultLanguage)
            .ShouldBe((1, 2, 3, 4L, 5, "de"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\n")]
    public void GivenBlankDefaultLanguage_WhenSet_ThenItIsRejected(string language) =>
        Should.Throw<ArgumentException>(() => new WebTemplateOptions { DefaultLanguage = language }).ParamName.ShouldBe("value");

    [Fact]
    public void GivenNullDefaultLanguage_WhenSet_ThenItIsKept() =>
        new WebTemplateOptions { DefaultLanguage = null }.DefaultLanguage.ShouldBeNull();

    [Fact]
    public void GivenNoSettings_WhenJsonOptionsCreated_ThenDefaultsAreCompactAnd64MiB()
    {
        var options = new WebTemplateJsonOptions();

        options.Indented.ShouldBeFalse();
        options.MaxOutputBytes.ShouldBe(67_108_864);
    }

    [Fact]
    public void GivenMediaType_WhenRead_ThenItIsTheWebTemplateType() =>
        WebTemplateJson.MediaType.ShouldBe("application/openehr.wt+json");
}
