// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Application.FhirSync;
using Microsoft.Extensions.Options;
using static Ignixa.OpenEhr.Web.Composition.StrictSettingParsers;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Binds <see cref="FhirSyncOptions"/> from <c>OpenEhr:FhirSync</c>, setting by setting, as
/// <see cref="FhirIntegrationOptionsSetup"/> binds the FHIR integration: every unknown key and every setting of the wrong
/// shape (a non-empty value on the section, on a list, on a tenant entry or on its <c>Auth</c> section; child keys under a
/// single value; list keys that are not the indices 0 to n-1) is collected and thrown as one
/// <see cref="OptionsValidationException"/> that names the keys, never the values (a bearer token or a client secret
/// included). Values are read strictly (<see cref="StrictSettingParsers"/>): integers as an optional sign and ASCII digits,
/// <c>Enabled</c> as <c>true</c> or <c>false</c> in any case, time spans as <c>[d.]hh:mm:ss[.fffffff]</c>,
/// <c>InitialStart</c> as <c>yyyy-MM-ddTHH:mm:ss[.fffffff]</c> with a required <c>Z</c> or <c>±hh:mm</c> offset, and
/// <c>DeleteMode</c> and <c>Auth:Mode</c> as one of their names in any case (not a number). The rules on the values
/// themselves are the Application's (<see cref="FhirSyncOptionsValidator"/>), applied by
/// <see cref="FhirSyncOptionsValidation"/>.
/// </summary>
internal sealed class FhirSyncOptionsSetup(IConfiguration configuration) : IConfigureOptions<FhirSyncOptions>
{
    /// <summary>The configuration section the options bind from.</summary>
    public const string SectionName = "OpenEhr:FhirSync";

    private const string TenantSettingsOf = "a FHIR sync tenant";
    private const string AuthSettingsOf = "a FHIR sync tenant's Auth";

    private static readonly Dictionary<string, Setter<FhirSyncTenantOptions>> TenantSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(FhirSyncTenantOptions.TenantId)] = Integer<FhirSyncTenantOptions>((o, v) => o.TenantId = v),
        [nameof(FhirSyncTenantOptions.Enabled)] = Parsed<FhirSyncTenantOptions, bool>(TryParseBoolean, "true or false", (o, v) => o.Enabled = v),
        [nameof(FhirSyncTenantOptions.Interval)] = Duration<FhirSyncTenantOptions>((o, v) => o.Interval = v),
        [nameof(FhirSyncTenantOptions.Overlap)] = Duration<FhirSyncTenantOptions>((o, v) => o.Overlap = v),
        [nameof(FhirSyncTenantOptions.Skew)] = Duration<FhirSyncTenantOptions>((o, v) => o.Skew = v),
        [nameof(FhirSyncTenantOptions.InitialStart)] = Parsed<FhirSyncTenantOptions, DateTimeOffset>(
            TryParseInstant, $"an instant with an offset ({InstantFormat})", (o, v) => o.InitialStart = v),
        [nameof(FhirSyncTenantOptions.PageSize)] = Integer<FhirSyncTenantOptions>((o, v) => o.PageSize = v),
        [nameof(FhirSyncTenantOptions.MaxPagesPerRun)] = Integer<FhirSyncTenantOptions>((o, v) => o.MaxPagesPerRun = v),
        [nameof(FhirSyncTenantOptions.MaxResponseBytes)] = Integer<FhirSyncTenantOptions>((o, v) => o.MaxResponseBytes = v),
        [nameof(FhirSyncTenantOptions.MaxWindowBytes)] = Parsed<FhirSyncTenantOptions, long>(TryParseLong, "an integer", (o, v) => o.MaxWindowBytes = v),
        [nameof(FhirSyncTenantOptions.RequestTimeout)] = Duration<FhirSyncTenantOptions>((o, v) => o.RequestTimeout = v),
        [nameof(FhirSyncTenantOptions.RunTimeout)] = Duration<FhirSyncTenantOptions>((o, v) => o.RunTimeout = v),
        [nameof(FhirSyncTenantOptions.MaxAttempts)] = Integer<FhirSyncTenantOptions>((o, v) => o.MaxAttempts = v),
        [nameof(FhirSyncTenantOptions.DeleteMode)] = Parsed<FhirSyncTenantOptions, FhirSyncDeleteMode>(
            TryParseEnum, EnumNames<FhirSyncDeleteMode>(), (o, v) => o.DeleteMode = v),
        [nameof(FhirSyncTenantOptions.TemplateId)] = Text<FhirSyncTenantOptions>((o, v) => o.TemplateId = v),
    };

    private static readonly Dictionary<string, Setter<FhirSyncAuthOptions>> AuthSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(FhirSyncAuthOptions.Mode)] = Parsed<FhirSyncAuthOptions, FhirSyncAuthMode>(TryParseEnum, EnumNames<FhirSyncAuthMode>(), (o, v) => o.Mode = v),
        [nameof(FhirSyncAuthOptions.BearerToken)] = Text<FhirSyncAuthOptions>((o, v) => o.BearerToken = v),
        [nameof(FhirSyncAuthOptions.TokenEndpoint)] = Text<FhirSyncAuthOptions>((o, v) => o.TokenEndpoint = v),
        [nameof(FhirSyncAuthOptions.ClientId)] = Text<FhirSyncAuthOptions>((o, v) => o.ClientId = v),
        [nameof(FhirSyncAuthOptions.ClientSecret)] = Text<FhirSyncAuthOptions>((o, v) => o.ClientSecret = v),
        [nameof(FhirSyncAuthOptions.Scope)] = Text<FhirSyncAuthOptions>((o, v) => o.Scope = v),
    };

    // Applies one single-valued setting's text (null when it has neither a value nor children) to the options, or adds a
    // failure naming the key.
    private delegate void Setter<in T>(T options, string? text, string key, List<string> failures);

    private delegate bool Parser<TValue>(string? text, out TValue value);

    /// <inheritdoc />
    /// <exception cref="OptionsValidationException">A setting is not known, not of its shape or not of its type.</exception>
    public void Configure(FhirSyncOptions options)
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
            if (setting.Key.Equals(nameof(FhirSyncOptions.Tenants), StringComparison.OrdinalIgnoreCase))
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
            throw new OptionsValidationException(Options.DefaultName, typeof(FhirSyncOptions), failures);
        }
    }

    private static FhirSyncTenantOptions Tenant(IConfigurationSection entry, string entryKey, List<string> failures)
    {
        var tenant = new FhirSyncTenantOptions();
        Apply(tenant, entry, entryKey, TenantSettings, TenantSettingsOf, failures, setting =>
        {
            if (!setting.Key.Equals(nameof(FhirSyncTenantOptions.Auth), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            Apply(tenant.Auth, setting, $"{entryKey}:{setting.Key}", AuthSettings, AuthSettingsOf, failures, _ => false);
            return true;
        });

        return tenant;
    }

    // Applies every child of a section of settings; a child that is neither a known single value nor taken by section
    // (a nested section) is an unknown key.
    private static void Apply<T>(
        T options,
        IConfigurationSection section,
        string sectionKey,
        Dictionary<string, Setter<T>> settings,
        string settingsOf,
        List<string> failures,
        Func<IConfigurationSection, bool> nested)
    {
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{sectionKey} must be a section of settings.");
        }

        foreach (IConfigurationSection setting in section.GetChildren())
        {
            string key = $"{sectionKey}:{setting.Key}";
            if (settings.TryGetValue(setting.Key, out Setter<T>? set))
            {
                // A setting with child keys has no single value (ScalarValue); one with neither is an empty value.
                if (setting.ScalarValue() is null && setting.GetChildren().Any())
                {
                    failures.Add($"{key} must be a single value.");
                }
                else
                {
                    set(options, setting.Value, key, failures);
                }
            }
            else if (!nested(setting))
            {
                failures.Add($"{key} is not a setting of {settingsOf}.");
            }
        }
    }

    // The entries of a list in index order. Keys must be canonical indices (0, or digits without a leading zero) forming
    // 0..n-1, so the Application's Tenants[i] names the configuration's own key.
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

    private static bool IsListIndex(string key, out int index)
    {
        index = 0;

        return key is "0" or [>= '1' and <= '9', ..]
            && key.All(char.IsAsciiDigit)
            && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    private static Setter<T> Text<T>(Action<T, string?> set) => (options, text, _, _) => set(options, text);

    private static Setter<T> Integer<T>(Action<T, int> set) => Parsed<T, int>(TryParseInteger, "an integer", set);

    private static Setter<T> Duration<T>(Action<T, TimeSpan> set) => Parsed<T, TimeSpan>(TryParseDuration, $"a time span ({DurationFormat})", set);

    // The failure states the requirement, never the text: it may be a credential set under the wrong key.
    private static Setter<T> Parsed<T, TValue>(Parser<TValue> parse, string requirement, Action<T, TValue> set) =>
        (options, text, key, failures) =>
        {
            if (parse(text, out TValue value))
            {
                set(options, value);
            }
            else
            {
                failures.Add($"{key} must be {requirement}.");
            }
        };
}
