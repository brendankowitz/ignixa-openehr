// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>
/// Reads <see cref="OpenEhrAqlOptions"/> from <c>OpenEhr:Api:Aql</c>, setting by setting (names compared
/// case-insensitively, as the configuration binder does). A plain bind would ignore an unknown key (a misspelt
/// <c>Enabled</c> would silently leave AQL off) and report an unreadable value with the value in its message, so every
/// unknown key, unreadable value or setting of the wrong shape (child keys under a single value, a non-empty value on the
/// section itself) is collected and thrown as one <see cref="OptionsValidationException"/> naming the keys, never the
/// values. Ranges are <see cref="OpenEhrAqlOptionsValidator"/>'s.
/// </summary>
internal sealed class OpenEhrAqlOptionsSetup(IConfiguration configuration) : IConfigureOptions<OpenEhrAqlOptions>
{
    private static readonly Dictionary<string, Action<OpenEhrAqlOptions, int>> Limits = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(OpenEhrAqlOptions.MaxQueryLength)] = (o, v) => o.MaxQueryLength = v,
        [nameof(OpenEhrAqlOptions.MaxQueryParameters)] = (o, v) => o.MaxQueryParameters = v,
        [nameof(OpenEhrAqlOptions.MaxQueryParameterValueLength)] = (o, v) => o.MaxQueryParameterValueLength = v,
    };

    /// <inheritdoc />
    /// <exception cref="OptionsValidationException">A setting is not readable or not known.</exception>
    public void Configure(OpenEhrAqlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        IConfigurationSection section = configuration.GetSection(OpenEhrAqlOptions.SectionName);
        List<string> failures = [];

        // An empty value is no section, as an empty JSON object is not (and as WebApplicationFactory passes every parent
        // section of the settings it is given).
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{OpenEhrAqlOptions.SectionName} must be a section of settings.");
        }

        foreach (IConfigurationSection setting in section.GetChildren())
        {
            Apply(options, setting, failures);
        }

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(OpenEhrAqlOptions), failures);
        }
    }

    private static void Apply(OpenEhrAqlOptions options, IConfigurationSection setting, List<string> failures)
    {
        string key = $"{OpenEhrAqlOptions.SectionName}:{setting.Key}";
        if (setting.Key.Equals(nameof(OpenEhrAqlOptions.Enabled), StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseBoolean(ScalarValue(setting), out bool enabled))
            {
                options.Enabled = enabled;
            }
            else
            {
                failures.Add($"{key} must be true or false.");
            }
        }
        else if (Limits.TryGetValue(setting.Key, out Action<OpenEhrAqlOptions, int>? set))
        {
            string? text = ScalarValue(setting);
            if (IsInteger(text) && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int limit))
            {
                set(options, limit);
            }
            else
            {
                failures.Add($"{key} must be an integer.");
            }
        }
        else
        {
            failures.Add($"{key} is not a setting of {OpenEhrAqlOptions.SectionName}.");
        }
    }

    // A single-valued setting with child keys has the wrong shape; its value is then not read.
    private static string? ScalarValue(IConfigurationSection setting) => setting.GetChildren().Any() ? null : setting.Value;

    // An optional sign then ASCII digits only: int.TryParse ignores trailing NULs whatever its NumberStyles.
    private static bool IsInteger(string? text)
    {
        ReadOnlySpan<char> digits = text is ['+' or '-', ..] ? text.AsSpan(1) : text.AsSpan();

        return !digits.IsEmpty && !digits.ContainsAnyExceptInRange('0', '9');
    }

    // Exactly true or false in any case: bool.TryParse also accepts surrounding whitespace and trailing NULs.
    private static bool TryParseBoolean(string? text, out bool value)
    {
        value = string.Equals(text, bool.TrueString, StringComparison.OrdinalIgnoreCase);

        return value || string.Equals(text, bool.FalseString, StringComparison.OrdinalIgnoreCase);
    }
}
