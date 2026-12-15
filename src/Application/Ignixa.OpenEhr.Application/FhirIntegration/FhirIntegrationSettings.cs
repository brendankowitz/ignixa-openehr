// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The validated, immutable snapshot of <see cref="FhirIntegrationOptions"/>. Constructing it validates the options with
/// <see cref="FhirIntegrationOptionsValidator"/> and copies them, so later changes to the options have no effect.
/// <see cref="OpenEhrApplicationModule"/> constructs it when the container is built, so malformed configuration fails
/// startup. Thread-safe.
/// </summary>
public sealed class FhirIntegrationSettings
{
    private static readonly IReadOnlySet<SecurityLabel> NoLabels = FrozenSet<SecurityLabel>.Empty;

    private readonly FrozenDictionary<TenantId, FhirIntegrationTenant> _tenants;

    /// <summary>Initializes a new instance of the <see cref="FhirIntegrationSettings"/> class.</summary>
    /// <exception cref="InvalidOperationException">
    /// The options are invalid. The message lists every failure, each naming the option by its index and field and
    /// never quoting a configured value.
    /// </exception>
    public FhirIntegrationSettings(FhirIntegrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        IReadOnlyList<string> failures = FhirIntegrationOptionsValidator.Validate(options);
        if (failures.Count > 0)
        {
            throw new InvalidOperationException(
                "The FHIR integration options are invalid:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
        }

        BootstrapPath = options.BootstrapPath;
        _tenants = options.Tenants.ToFrozenDictionary(t => new TenantId(t.TenantId), Snapshot);
    }

    /// <summary>Gets the directory the tenants' templates and mappings are provisioned from, or null for none.</summary>
    public string? BootstrapPath { get; }

    /// <summary>Gets the tenants the integration serves.</summary>
    public IReadOnlyCollection<FhirIntegrationTenant> Tenants => _tenants.Values;

    /// <summary>Gets the configuration of <paramref name="tenantId"/>, if the integration serves it.</summary>
    public bool TryGetTenant(TenantId tenantId, [NotNullWhen(true)] out FhirIntegrationTenant? tenant) =>
        _tenants.TryGetValue(tenantId, out tenant);

    /// <summary>
    /// Gets the security labels the records of <paramref name="tenantId"/> carry; empty, so no label is carried, for a
    /// tenant the integration does not serve.
    /// </summary>
    public IReadOnlySet<SecurityLabel> CarriedSecurityLabels(TenantId tenantId) =>
        TryGetTenant(tenantId, out FhirIntegrationTenant? tenant) ? tenant.CarriedSecurityLabels : NoLabels;

    // Called only for validated options: every field is set and well formed, and each label has exactly one '|'.
    private static FhirIntegrationTenant Snapshot(FhirIntegrationTenantOptions tenant) =>
        new(
            new TenantId(tenant.TenantId),
            tenant.SourceBaseUrl!,
            tenant.CarriedSecurityLabels.Select(ParseLabel).ToFrozenSet(),
            tenant.ComposerName!,
            tenant.Language!,
            tenant.Territory!,
            tenant.Setting!,
            FhirIntegrationOptionsValidator.SettingRubrics[tenant.Setting!]);

    private static SecurityLabel ParseLabel(string entry)
    {
        int separator = entry.IndexOf('|', StringComparison.Ordinal);
        return new SecurityLabel(entry[..separator], entry[(separator + 1)..]);
    }
}
