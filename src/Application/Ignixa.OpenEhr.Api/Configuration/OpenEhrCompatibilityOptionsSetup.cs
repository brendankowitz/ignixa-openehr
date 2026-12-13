// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>
/// Reads <see cref="OpenEhrCompatibilityOptions"/> from <c>OpenEhr:Api:Compatibility</c>, setting by setting (names
/// compared case-insensitively, as the configuration binder does), as <see cref="OpenEhrAqlOptionsSetup"/> reads
/// <c>OpenEhr:Api:Aql</c>: every unknown key, unreadable value or setting of the wrong shape (child keys under a single
/// value, a non-empty value on the section itself) is collected and thrown as one <see cref="OptionsValidationException"/>
/// naming the keys, never the values.
/// </summary>
internal sealed class OpenEhrCompatibilityOptionsSetup(IConfiguration configuration) : IConfigureOptions<OpenEhrCompatibilityOptions>
{
    /// <inheritdoc />
    /// <exception cref="OptionsValidationException">A setting is not readable or not known.</exception>
    public void Configure(OpenEhrCompatibilityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        IConfigurationSection section = configuration.GetSection(OpenEhrCompatibilityOptions.SectionName);
        List<string> failures = [];

        // An empty value is no section, as an empty JSON object is not (and as WebApplicationFactory passes every parent
        // section of the settings it is given).
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{OpenEhrCompatibilityOptions.SectionName} must be a section of settings.");
        }

        foreach (IConfigurationSection setting in section.GetChildren())
        {
            Apply(options, setting, failures);
        }

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(OpenEhrCompatibilityOptions), failures);
        }
    }

    private static void Apply(OpenEhrCompatibilityOptions options, IConfigurationSection setting, List<string> failures)
    {
        string key = $"{OpenEhrCompatibilityOptions.SectionName}:{setting.Key}";
        if (!setting.Key.Equals(nameof(OpenEhrCompatibilityOptions.EmbedEhrStatusInEhr), StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"{key} is not a setting of {OpenEhrCompatibilityOptions.SectionName}.");
        }
        else if (StrictSettingValues.TryParseBoolean(StrictSettingValues.ScalarValue(setting), out bool embed))
        {
            options.EmbedEhrStatusInEhr = embed;
        }
        else
        {
            failures.Add($"{key} must be true or false.");
        }
    }
}
