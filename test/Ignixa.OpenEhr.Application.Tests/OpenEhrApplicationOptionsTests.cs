// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>The template validation limits of <see cref="OpenEhrApplicationOptions"/>: defaults, and positive only.</summary>
public sealed class OpenEhrApplicationOptionsTests
{
    [Fact]
    public void GivenNewOptions_WhenReadingTheWorkLimits_ThenTheyAreTheDefaults()
    {
        var options = new OpenEhrApplicationOptions();

        options.TemplateValidationMaxWorkUnitsPerComposition.ShouldBe(100_000);
        options.TemplateValidationMaxWorkUnitsPerCommand.ShouldBe(1_000_000);
        options.TemplateValidationMaxFindingsPerCommand.ShouldBe(1_000);
        options.TemplateValidationMaxFindingCharactersPerCommand.ShouldBe(256 * 1024);
        options.TemplateValidationMaxTemplatesPerCommand.ShouldBe(16);
        options.TemplateCatalogMaxEntries.ShouldBe(256);
        options.TemplateIdMaxUtf8Bytes.ShouldBe(256);
    }

    [Fact]
    public void GivenNewOptions_WhenReadingTheTemplateReuploadPolicy_ThenItReplacesUnreferencedTemplates()
    {
        new OpenEhrApplicationOptions().TemplateReupload.ShouldBe(TemplateReuploadPolicy.ReplaceUnreferenced);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-1)]
    public void GivenAValueThatIsNotANamedPolicy_WhenSettingTheTemplateReuploadPolicy_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateReupload = (TemplateReuploadPolicy)value);
        options.TemplateReupload.ShouldBe(TemplateReuploadPolicy.ReplaceUnreferenced);
        options.TemplateReupload = TemplateReuploadPolicy.Reject;
        options.TemplateReupload.ShouldBe(TemplateReuploadPolicy.Reject);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingTheTemplateIdByteLimit_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateIdMaxUtf8Bytes = value);
        options.TemplateIdMaxUtf8Bytes.ShouldBe(256);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingTheTemplateCatalogBound_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateCatalogMaxEntries = value);
        options.TemplateCatalogMaxEntries.ShouldBe(256);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingThePerCommandTemplatesLimit_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateValidationMaxTemplatesPerCommand = value);
        options.TemplateValidationMaxTemplatesPerCommand.ShouldBe(16);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingThePerCommandFindingsLimit_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateValidationMaxFindingsPerCommand = value);
        options.TemplateValidationMaxFindingsPerCommand.ShouldBe(1_000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingThePerCommandFindingCharactersLimit_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateValidationMaxFindingCharactersPerCommand = value);
        options.TemplateValidationMaxFindingCharactersPerCommand.ShouldBe(256 * 1024);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingThePerCompositionLimit_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateValidationMaxWorkUnitsPerComposition = value);
        options.TemplateValidationMaxWorkUnitsPerComposition.ShouldBe(100_000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingThePerCommandLimit_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.TemplateValidationMaxWorkUnitsPerCommand = value);
        options.TemplateValidationMaxWorkUnitsPerCommand.ShouldBe(1_000_000);
    }
}
