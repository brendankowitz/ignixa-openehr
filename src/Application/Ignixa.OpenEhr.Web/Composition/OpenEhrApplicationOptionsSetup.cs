// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Application;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Binds <see cref="OpenEhrApplicationOptions"/> from <c>OpenEhr:Application</c>, setting by setting. The options'
/// setters throw on invalid limits, which a plain configuration bind would surface as a reflection exception without the
/// key; here every bad value (and every unknown key, which would otherwise be silently ignored, and every setting given
/// the wrong shape: a non-empty value on the <c>OpenEhr:Application</c> section itself or the <c>TenantSystemIds</c> map,
/// child keys under a single-valued setting) is collected and thrown as one <see cref="OptionsValidationException"/> that
/// names the keys, never the values, so the host fails to start with a clear message.
/// </summary>
internal sealed class OpenEhrApplicationOptionsSetup(IConfiguration configuration) : IConfigureOptions<OpenEhrApplicationOptions>
{
    /// <summary>The configuration section the options bind from.</summary>
    public const string SectionName = "OpenEhr:Application";

    private static readonly Dictionary<string, Action<OpenEhrApplicationOptions, int>> Limits = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerComposition)] = (o, v) => o.TemplateValidationMaxWorkUnitsPerComposition = v,
        [nameof(OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerCommand)] = (o, v) => o.TemplateValidationMaxWorkUnitsPerCommand = v,
        [nameof(OpenEhrApplicationOptions.TemplateValidationMaxFindingsPerCommand)] = (o, v) => o.TemplateValidationMaxFindingsPerCommand = v,
        [nameof(OpenEhrApplicationOptions.TemplateValidationMaxFindingCharactersPerCommand)] = (o, v) => o.TemplateValidationMaxFindingCharactersPerCommand = v,
        [nameof(OpenEhrApplicationOptions.TemplateValidationMaxTemplatesPerCommand)] = (o, v) => o.TemplateValidationMaxTemplatesPerCommand = v,
        [nameof(OpenEhrApplicationOptions.TemplateCatalogMaxEntries)] = (o, v) => o.TemplateCatalogMaxEntries = v,
        [nameof(OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes)] = (o, v) => o.TemplateIdMaxUtf8Bytes = v,
    };

    /// <inheritdoc />
    /// <exception cref="OptionsValidationException">A setting is not valid or not known.</exception>
    public void Configure(OpenEhrApplicationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        IConfigurationSection section = configuration.GetSection(SectionName);

        // An empty value is no setting (WebApplicationFactory passes every parent section of its settings with one); any
        // other value on the section itself, a setting given one level too high say, is refused rather than ignored.
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{SectionName} must be a section of settings.");
        }

        foreach (IConfigurationSection setting in section.GetChildren())
        {
            if (!ApplicationFeatureOptionsSetup.OwnsSection(setting.Key))
            {
                Apply(options, setting, failures);
            }
        }

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(OpenEhrApplicationOptions), failures);
        }
    }

    private static void Apply(OpenEhrApplicationOptions options, IConfigurationSection setting, List<string> failures)
    {
        string key = $"{SectionName}:{setting.Key}";
        if (Limits.TryGetValue(setting.Key, out Action<OpenEhrApplicationOptions, int>? set))
        {
            string? text = setting.ScalarValue();
            if (!IsInteger(text) || !int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int limit) || limit <= 0)
            {
                failures.Add($"{key} must be a positive integer.");
                return;
            }

            set(options, limit);
        }
        else if (setting.Key.Equals(nameof(OpenEhrApplicationOptions.DefaultSystemId), StringComparison.OrdinalIgnoreCase))
        {
            if (setting.ScalarValue() is { } systemId)
            {
                options.DefaultSystemId = systemId;
            }
            else
            {
                failures.Add($"{key} must be a system id.");
            }
        }
        else if (setting.Key.Equals(nameof(OpenEhrApplicationOptions.DefaultCommitterName), StringComparison.OrdinalIgnoreCase))
        {
            if (setting.ScalarValue() is { } committerName)
            {
                options.DefaultCommitterName = committerName;
            }
            else
            {
                failures.Add($"{key} must be a name.");
            }
        }
        else if (setting.Key.Equals(nameof(OpenEhrApplicationOptions.TenantSystemIds), StringComparison.OrdinalIgnoreCase))
        {
            ApplyTenantSystemIds(options, setting, failures);
        }
        else
        {
            failures.Add($"{key} is not a setting of {SectionName}.");
        }
    }

    // Keys are tenant numbers in canonical form, as tenant routes are; the ids themselves are checked by the validator.
    // A value on the map itself (OpenEhr__Application__TenantSystemIds=x, say) is refused rather than ignored: ignored,
    // every tenant would silently get DefaultSystemId and the version uids it stamps would name the wrong system. An
    // empty value names no system id, so it is no map, as an empty JSON object is (and as WebApplicationFactory passes
    // every parent section of the settings it is given).
    private static void ApplyTenantSystemIds(OpenEhrApplicationOptions options, IConfigurationSection section, List<string> failures)
    {
        string mapKey = $"{SectionName}:{section.Key}";
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{mapKey} must be a map of tenant numbers to system ids.");
            return;
        }

        foreach (IConfigurationSection tenant in section.GetChildren())
        {
            string key = $"{mapKey}:{tenant.Key}";
            if (tenant.Key is not [>= '1' and <= '9', ..]
                || !tenant.Key.All(char.IsAsciiDigit)
                || !int.TryParse(tenant.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int tenantNumber))
            {
                failures.Add($"{key} is not a tenant number (a positive integer; tenant 0 is reserved).");
            }
            else if (tenant.ScalarValue() is { } systemId)
            {
                options.TenantSystemIds[tenantNumber] = systemId;
            }
            else
            {
                failures.Add($"{key} must be a system id.");
            }
        }
    }

    // An optional sign then ASCII digits only: int.TryParse ignores trailing NULs whatever its NumberStyles.
    private static bool IsInteger(string? text)
    {
        ReadOnlySpan<char> digits = text is ['+' or '-', ..] ? text.AsSpan(1) : text.AsSpan();

        return !digits.IsEmpty && !digits.ContainsAnyExceptInRange('0', '9');
    }
}
