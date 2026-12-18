// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Templates;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Binds the feature sections under <c>OpenEhr:Application</c> without overriding defaults for absent keys.
/// Bad shapes, keys and values fail startup with diagnostics that name keys, not values.
/// </summary>
internal sealed class ApplicationFeatureOptionsSetup(IConfiguration configuration) :
    IConfigureOptions<AqlGuardrailOptions>,
    IConfigureOptions<DirectoryGuardrailOptions>,
    IConfigureOptions<TemplateUploadOptions>
{
    private const string AqlSection = "AqlGuardrails";
    private const string DirectorySection = "DirectoryGuardrails";
    private const string TemplateSection = "TemplateUpload";

    private static readonly Dictionary<string, Action<AqlGuardrailOptions, int>> AqlLimits = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(AqlGuardrailOptions.DefaultFetch)] = (o, v) => o.DefaultFetch = v,
        [nameof(AqlGuardrailOptions.MaxFetch)] = (o, v) => o.MaxFetch = v,
        [nameof(AqlGuardrailOptions.MaxLimit)] = (o, v) => o.MaxLimit = v,
    };

    private static readonly Dictionary<string, Action<DirectoryGuardrailOptions, int>> DirectoryLimits = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(DirectoryGuardrailOptions.MaxDepth)] = (o, v) => o.MaxDepth = v,
        [nameof(DirectoryGuardrailOptions.MaxItemsPerFolder)] = (o, v) => o.MaxItemsPerFolder = v,
        [nameof(DirectoryGuardrailOptions.MaxFolders)] = (o, v) => o.MaxFolders = v,
    };

    /// <summary>Whether this setup owns the named child of the Application section.</summary>
    public static bool OwnsSection(string key) =>
        key.Equals(AqlSection, StringComparison.OrdinalIgnoreCase)
        || key.Equals(DirectorySection, StringComparison.OrdinalIgnoreCase)
        || key.Equals(TemplateSection, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public void Configure(AqlGuardrailOptions options) =>
        ConfigureSection<AqlGuardrailOptions>(AqlSection, (setting, failures) => ApplyLimit(options, AqlLimits, setting, failures));

    /// <inheritdoc />
    public void Configure(DirectoryGuardrailOptions options) =>
        ConfigureSection<DirectoryGuardrailOptions>(DirectorySection, (setting, failures) => ApplyLimit(options, DirectoryLimits, setting, failures));

    /// <inheritdoc />
    public void Configure(TemplateUploadOptions options) =>
        ConfigureSection<TemplateUploadOptions>(TemplateSection, (setting, failures) =>
        {
            if (!setting.Key.Equals(nameof(TemplateUploadOptions.Reupload), StringComparison.OrdinalIgnoreCase))
            {
                failures.Add(UnknownSetting(setting));
            }
            else if (StrictSettingParsers.TryParseEnum(setting.ScalarValue(), out TemplateReuploadPolicy reupload))
            {
                options.Reupload = reupload;
            }
            else
            {
                failures.Add($"{setting.Path} must be {StrictSettingParsers.EnumNames<TemplateReuploadPolicy>()}.");
            }
        });

    private static string UnknownSetting(IConfigurationSection setting) => $"{setting.Path} is not a setting.";

    private static void ApplyLimit<TOptions>(
        TOptions options,
        Dictionary<string, Action<TOptions, int>> limits,
        IConfigurationSection setting,
        List<string> failures)
    {
        if (!limits.TryGetValue(setting.Key, out Action<TOptions, int>? set))
        {
            failures.Add(UnknownSetting(setting));
        }
        else if (StrictSettingParsers.TryParseInteger(setting.ScalarValue(), out int limit) && limit > 0)
        {
            set(options, limit);
        }
        else
        {
            failures.Add($"{setting.Path} must be a positive integer.");
        }
    }

    private void ConfigureSection<TOptions>(string name, Action<IConfigurationSection, List<string>> apply)
    {
        IConfigurationSection section = configuration.GetSection($"{OpenEhrApplicationOptionsSetup.SectionName}:{name}");
        List<string> failures = [];

        // As with the parent Application section, an empty value can be a placeholder from a configuration provider.
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{section.Path} must be a section of settings.");
        }

        foreach (IConfigurationSection setting in section.GetChildren())
        {
            apply(setting, failures);
        }

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(TOptions), failures);
        }
    }
}
