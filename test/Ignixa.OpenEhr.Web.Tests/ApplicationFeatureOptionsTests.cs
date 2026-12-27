// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Tests;

public sealed class ApplicationFeatureOptionsTests
{
    private const string ApplicationSection = "OpenEhr:Application";

    [Fact]
    public Task GivenEveryAqlGuardrailIsConfigured_WhenHostStarts_ThenTheContainerUsesTheBoundOptions() =>
        CheckConfiguredOptions<AqlGuardrailOptions>("AqlGuardrails", new Dictionary<string, (string Text, object Expected)>
        {
            ["DefaultFetch"] = ("+11", 11),
            ["MaxFetch"] = ("23", 23),
            ["MaxLimit"] = ("31", 31),
        });

    [Fact]
    public Task GivenEveryDirectoryGuardrailIsConfigured_WhenHostStarts_ThenTheContainerUsesTheBoundOptions() =>
        CheckConfiguredOptions<DirectoryGuardrailOptions>("DirectoryGuardrails", new Dictionary<string, (string Text, object Expected)>
        {
            ["MaxDepth"] = ("4", 4),
            ["MaxItemsPerFolder"] = ("17", 17),
            ["MaxFolders"] = ("41", 41),
        });

    [Fact]
    public Task GivenEveryTemplateUploadOptionIsConfigured_WhenHostStarts_ThenTheContainerUsesTheBoundOptions() =>
        CheckConfiguredOptions<TemplateUploadOptions>("TemplateUpload", new Dictionary<string, (string Text, object Expected)>
        {
            ["Reupload"] = ("replaceunreferenced", TemplateReuploadPolicy.ReplaceUnreferenced),
        });

    [Fact]
    public async Task GivenACompleteSdtTerminologyRow_WhenHostStarts_ThenTheApplicationUsesTheBoundRow()
    {
        const string row = ApplicationSection + ":Sdt:TerminologyRows:0";
        await using WebFactory factory = new WebFactory()
            .WithSetting($"{row}:Group", "participation mode")
            .WithSetting($"{row}:Language", "en")
            .WithSetting($"{row}:Code", "test-code")
            .WithSetting($"{row}:Display", "Test mode");

        using HttpClient client = factory.CreateClient();

        var rowSnapshot = factory.Services.GetRequiredService<SdtSettings>().TerminologyRows.ShouldHaveSingleItem();
        rowSnapshot.Group.ShouldBe("participation mode");
        rowSnapshot.Language.ShouldBe("en");
        rowSnapshot.Code.ShouldBe("test-code");
        rowSnapshot.Display.ShouldBe("Test mode");
    }

    [Theory]
    [InlineData("00:00:07")]
    [InlineData(null)]
    public async Task GivenAnOptionalSdtDeadline_WhenHostStarts_ThenTheApplicationUsesTheConfiguredOrDefaultLimit(string? value)
    {
        await using var factory = new WebFactory();
        if (value is not null)
        {
            factory.WithSetting($"{ApplicationSection}:Sdt:MaxElapsedTime", value);
        }

        using HttpClient client = factory.CreateClient();

        factory.Services.GetRequiredService<SdtSettings>().MaxElapsedTime.ShouldBe(TimeSpan.FromSeconds(value is null ? 30 : 7));
    }

    [Theory]
    [InlineData("SdtSecretValue", "must be a time span")]
    [InlineData("00:00:00", "the elapsed-time limit is not greater than zero")]
    [InlineData("10675199.02:48:05.4775807", "the elapsed-time limit is not greater than zero")]
    public void GivenAnInvalidSdtDeadline_WhenHostStarts_ThenTheFailureNamesTheRuleWithoutEchoingTheValue(string value, string rule)
    {
        using WebFactory factory = new WebFactory().WithSetting($"{ApplicationSection}:Sdt:MaxElapsedTime", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("MaxElapsedTime");
        failure.ShouldContain(rule);
        failure.ShouldNotContain(value);
    }

    [Theory]
    [InlineData("TerminologyRows:1:Group", "TerminologyRows")]
    [InlineData("TerminologyRows:0:Unknown", "TerminologyRows:0:Unknown")]
    public void GivenAMalformedSdtSetting_WhenHostStarts_ThenTheFailureNamesTheKeyButNotTheValue(
        string key, string expectedPath)
    {
        using WebFactory factory = new WebFactory()
            .WithSetting($"{ApplicationSection}:Sdt:{key}", "SdtSecretValue");

        string failure = factory.StartupFailure();

        failure.ShouldContain($"{ApplicationSection}:Sdt:{expectedPath}");
        failure.ShouldNotContain("SdtSecretValue");
    }

    [Fact]
    public async Task GivenTheFeatureSectionsAreOmitted_WhenHostStarts_ThenTheApplicationKeepsItsDefaults()
    {
        await using var factory = new WebFactory();
        using HttpClient client = factory.CreateClient();

        AqlGuardrailOptions aql = factory.Services.GetRequiredService<AqlGuardrailOptions>();
        aql.DefaultFetch.ShouldBeNull();
        aql.MaxFetch.ShouldBeNull();
        aql.MaxLimit.ShouldBeNull();
        factory.Services.GetRequiredService<TemplateUploadOptions>().Reupload.ShouldBe(TemplateReuploadPolicy.Reject);
        DirectoryGuardrailOptions directory = factory.Services.GetRequiredService<DirectoryGuardrailOptions>();
        directory.MaxDepth.ShouldBe(32);
        directory.MaxItemsPerFolder.ShouldBe(1000);
        directory.MaxFolders.ShouldBe(1000);
    }

    [Theory]
    [InlineData("AqlGuardrails", "Q10cSecret", "must be a section of settings.")]
    [InlineData("TemplateUpload", "Q10cSecret", "must be a section of settings.")]
    [InlineData("DirectoryGuardrails", "Q10cSecret", "must be a section of settings.")]
    [InlineData("AqlGuardrails:Fetch", "Q10cSecret", "is not a setting")]
    [InlineData("TemplateUpload:Policy", "Q10cSecret", "is not a setting")]
    [InlineData("DirectoryGuardrails:0", "Q10cSecret", "is not a setting")]
    [InlineData("AqlGuardrails:DefaultFetch", "0", "must be a positive integer.")]
    [InlineData("AqlGuardrails:MaxFetch", "-1", "must be a positive integer.")]
    [InlineData("AqlGuardrails:MaxLimit", "2147483648", "must be a positive integer.")]
    [InlineData("AqlGuardrails:MaxLimit", "", "must be a positive integer.")]
    [InlineData("DirectoryGuardrails:MaxDepth", "4\0", "must be a positive integer.")]
    [InlineData("DirectoryGuardrails:MaxItemsPerFolder", " 4", "must be a positive integer.")]
    [InlineData("DirectoryGuardrails:MaxFolders", "Q10cSecret", "must be a positive integer.")]
    [InlineData("TemplateUpload:Reupload", "Q10cSecret", "must be Reject or ReplaceUnreferenced.")]
    [InlineData("TemplateUpload:Reupload", "1", "must be Reject or ReplaceUnreferenced.")]
    [InlineData("TemplateUpload:Reupload", "Reject, ReplaceUnreferenced", "must be Reject or ReplaceUnreferenced.")]
    [InlineData("TemplateUpload:Reupload", "Reject\0", "must be Reject or ReplaceUnreferenced.")]
    public void GivenAnInvalidFeatureSetting_WhenHostStarts_ThenValidationNamesTheKeyButNotTheValue(
        string key, string value, string rule)
    {
        using WebFactory factory = new WebFactory().WithSetting($"{ApplicationSection}:{key}", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain($"{ApplicationSection}:{key} {rule}");
        failure.ShouldNotContain("Q10cSecret");
    }

    [Theory]
    [InlineData("AqlGuardrails", "Q10cSecret", "DefaultFetch", "4", "must be a section of settings.")]
    [InlineData("AqlGuardrails:DefaultFetch", "4", "0", "Q10cSecret", "must be a positive integer.")]
    [InlineData("DirectoryGuardrails:MaxFolders", "4", "child", "Q10cSecret", "must be a positive integer.")]
    [InlineData("TemplateUpload:Reupload", "Reject", "child", "Q10cSecret", "must be Reject or ReplaceUnreferenced.")]
    public void GivenAFeatureSettingHasAValueAndChildren_WhenHostStarts_ThenNeitherShapeIsSilentlyIgnored(
        string key, string value, string child, string childValue, string rule)
    {
        using WebFactory factory = new WebFactory()
            .WithSetting($"{ApplicationSection}:{key}", value)
            .WithSetting($"{ApplicationSection}:{key}:{child}", childValue);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain($"{ApplicationSection}:{key} {rule}");
        failure.ShouldNotContain("Q10cSecret");
    }

    [Fact]
    public void GivenDefaultFetchExceedsMaxFetch_WhenHostStarts_ThenApplicationRejectsThePair()
    {
        using WebFactory factory = new WebFactory()
            .WithSetting($"{ApplicationSection}:AqlGuardrails:DefaultFetch", "21")
            .WithSetting($"{ApplicationSection}:AqlGuardrails:MaxFetch", "20");

        factory.StartupFailure().ShouldContain("AqlGuardrailOptions.DefaultFetch must not exceed AqlGuardrailOptions.MaxFetch.");
    }

    private static async Task CheckConfiguredOptions<TOptions>(
        string section, Dictionary<string, (string Text, object Expected)> settings)
        where TOptions : class
    {
        await using var factory = new WebFactory();
        PropertyInfo[] properties = typeof(TOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod?.IsPublic == true)
            .ToArray();
        properties.Select(property => property.Name).ShouldBe(settings.Keys, ignoreOrder: true);
        foreach (PropertyInfo property in properties)
        {
            factory.WithSetting($"{ApplicationSection}:{section}:{property.Name}", settings[property.Name].Text);
        }

        using HttpClient client = factory.CreateClient();
        TOptions resolved = factory.Services.GetRequiredService<TOptions>();
        resolved.ShouldBeSameAs(factory.Services.GetRequiredService<IOptions<TOptions>>().Value);
        foreach (PropertyInfo property in properties)
        {
            property.GetValue(resolved).ShouldBe(settings[property.Name].Expected);
        }
    }
}
