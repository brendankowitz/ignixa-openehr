// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Binds <see cref="FhirIntegrationOptions"/> from <c>OpenEhr:FhirIntegration</c>, setting by setting, as the other
/// <c>OpenEhr</c> setups do: every unknown key, every non-integer tenant number and every setting of the wrong shape (a
/// non-empty value on the section, on a list or on a tenant entry; child keys under a single value; list keys that are
/// not the indices 0 to n-1) is collected and thrown as one <see cref="OptionsValidationException"/> that names the keys,
/// never the values. The rules on the values themselves are the Application's (<see cref="FhirIntegrationOptionsValidator"/>),
/// applied by <see cref="FhirIntegrationOptionsValidation"/>. A list must be indexed from 0 without gaps so that the
/// Application's option paths (<c>Tenants[i]</c>) are the configuration's indices (<c>Tenants:i</c>).
/// </summary>
internal sealed class FhirIntegrationOptionsSetup(IConfiguration configuration) : IConfigureOptions<FhirIntegrationOptions>
{
    /// <summary>The configuration section the options bind from.</summary>
    public const string SectionName = "OpenEhr:FhirIntegration";

    private static readonly Dictionary<string, Action<FhirIntegrationTenantOptions, string>> TenantTexts = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(FhirIntegrationTenantOptions.SourceBaseUrl)] = (o, v) => o.SourceBaseUrl = v,
        [nameof(FhirIntegrationTenantOptions.ComposerName)] = (o, v) => o.ComposerName = v,
        [nameof(FhirIntegrationTenantOptions.Language)] = (o, v) => o.Language = v,
        [nameof(FhirIntegrationTenantOptions.Territory)] = (o, v) => o.Territory = v,
        [nameof(FhirIntegrationTenantOptions.Setting)] = (o, v) => o.Setting = v,
    };

    /// <inheritdoc />
    /// <exception cref="OptionsValidationException">A setting is not known or not of its shape.</exception>
    public void Configure(FhirIntegrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        IConfigurationSection section = configuration.GetSection(SectionName);

        // An empty value is no setting (WebApplicationFactory passes every parent section of its settings with one).
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{SectionName} must be a section of settings.");
        }

        foreach (IConfigurationSection setting in section.GetChildren())
        {
            string key = $"{SectionName}:{setting.Key}";
            if (Is(setting, nameof(FhirIntegrationOptions.BootstrapPath)))
            {
                if (Scalar(setting, key, failures) is { } path)
                {
                    options.BootstrapPath = path;
                }
            }
            else if (Is(setting, nameof(FhirIntegrationOptions.Tenants)))
            {
                foreach (IConfigurationSection entry in ListItems(setting, key, failures))
                {
                    options.Tenants.Add(Tenant(entry, $"{key}:{entry.Key}", failures));
                }
            }
            else
            {
                failures.Add($"{key} is not a setting of {SectionName}.");
            }
        }

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(FhirIntegrationOptions), failures);
        }
    }

    private static FhirIntegrationTenantOptions Tenant(IConfigurationSection entry, string entryKey, List<string> failures)
    {
        var tenant = new FhirIntegrationTenantOptions();
        if (entry.Value is { Length: > 0 })
        {
            failures.Add($"{entryKey} must be a section of settings.");
        }

        foreach (IConfigurationSection setting in entry.GetChildren())
        {
            string key = $"{entryKey}:{setting.Key}";
            if (Is(setting, nameof(FhirIntegrationTenantOptions.TenantId)))
            {
                string? text = setting.ScalarValue();
                if (IsInteger(text) && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int tenantId))
                {
                    tenant.TenantId = tenantId;
                }
                else
                {
                    failures.Add($"{key} must be an integer.");
                }
            }
            else if (TenantTexts.TryGetValue(setting.Key, out Action<FhirIntegrationTenantOptions, string>? set))
            {
                if (Scalar(setting, key, failures) is { } text)
                {
                    set(tenant, text);
                }
            }
            else if (Is(setting, nameof(FhirIntegrationTenantOptions.CarriedSecurityLabels)))
            {
                foreach (IConfigurationSection label in ListItems(setting, key, failures))
                {
                    if (Scalar(label, $"{key}:{label.Key}", failures) is { } text)
                    {
                        tenant.CarriedSecurityLabels.Add(text);
                    }
                }
            }
            else
            {
                failures.Add($"{key} is not a setting of a FHIR integration tenant.");
            }
        }

        return tenant;
    }

    // The entries of a list in index order. Keys must be canonical indices (0, or digits without a leading zero) forming
    // 0..n-1, so the Application's Tenants[i] and CarriedSecurityLabels[k] name the configuration's own keys.
    private static IEnumerable<IConfigurationSection> ListItems(IConfigurationSection list, string key, List<string> failures)
    {
        if (list.Value is { Length: > 0 })
        {
            failures.Add($"{key} must be a list.");
            return [];
        }

        List<(int Index, IConfigurationSection Entry)> entries = [];
        foreach (IConfigurationSection entry in list.GetChildren())
        {
            if (IsListIndex(entry.Key, out int index))
            {
                entries.Add((index, entry));
            }
            else
            {
                failures.Add($"{key}:{entry.Key} is not a list index.");
            }
        }

        entries.Sort((left, right) => left.Index.CompareTo(right.Index));
        if (entries.Where((entry, position) => entry.Index != position).Any())
        {
            failures.Add($"{key} must be a list indexed from 0 without gaps.");
        }

        return entries.Select(entry => entry.Entry);
    }

    private static string? Scalar(IConfigurationSection setting, string key, List<string> failures)
    {
        // A setting with child keys has no single value (ScalarValue); one with neither is an empty value.
        string? value = setting.ScalarValue();
        if (value is null && setting.GetChildren().Any())
        {
            failures.Add($"{key} must be a single value.");
        }

        return value;
    }

    private static bool Is(IConfigurationSection setting, string name) => setting.Key.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool IsListIndex(string key, out int index)
    {
        index = 0;

        return key is "0" or [>= '1' and <= '9', ..]
            && key.All(char.IsAsciiDigit)
            && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    // An optional sign then ASCII digits only: int.TryParse ignores trailing NULs whatever its NumberStyles.
    private static bool IsInteger(string? text)
    {
        ReadOnlySpan<char> digits = text is ['+' or '-', ..] ? text.AsSpan(1) : text.AsSpan();

        return !digits.IsEmpty && !digits.ContainsAnyExceptInRange('0', '9');
    }
}
