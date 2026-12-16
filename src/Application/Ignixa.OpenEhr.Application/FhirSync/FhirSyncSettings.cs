// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The validated, immutable snapshot of <see cref="FhirSyncOptions"/>. Constructing it validates the options with
/// <see cref="FhirSyncOptionsValidator"/> against the FHIR integration's tenants and copies them, so later changes to
/// the options have no effect. <see cref="OpenEhrApplicationModule"/> constructs it when the container is built, so
/// malformed configuration fails startup. Thread-safe.
/// </summary>
public sealed class FhirSyncSettings
{
    private readonly FrozenDictionary<TenantId, FhirSyncTenant> _tenants;

    /// <summary>Initializes a new instance of the <see cref="FhirSyncSettings"/> class.</summary>
    /// <param name="options">The sync options.</param>
    /// <param name="integration">The FHIR integration settings, whose tenants and source base URLs the sync uses.</param>
    /// <exception cref="InvalidOperationException">
    /// The options are invalid. The message lists every failure, each naming the option by its index and field and
    /// never quoting a configured value.
    /// </exception>
    public FhirSyncSettings(FhirSyncOptions options, FhirIntegrationSettings integration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(integration);
        IReadOnlyList<string> failures = FhirSyncOptionsValidator.Validate(options, integration);
        if (failures.Count > 0)
        {
            throw new InvalidOperationException(
                "The FHIR sync options are invalid:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
        }

        _tenants = options.Tenants.ToFrozenDictionary(
            t => new TenantId(t.TenantId),
            t => new FhirSyncTenant(t, Source(integration, t.TenantId)));
    }

    /// <summary>Gets the tenants the sync job polls (enabled or not).</summary>
    public IReadOnlyCollection<FhirSyncTenant> Tenants => _tenants.Values;

    /// <summary>Gets the sync configuration of <paramref name="tenantId"/>, if it has one.</summary>
    public bool TryGetTenant(TenantId tenantId, [NotNullWhen(true)] out FhirSyncTenant? tenant) =>
        _tenants.TryGetValue(tenantId, out tenant);

    // The validator guarantees every sync tenant is an integration tenant.
    private static FhirIntegrationTenant Source(FhirIntegrationSettings integration, int tenantId) =>
        integration.TryGetTenant(new TenantId(tenantId), out FhirIntegrationTenant? source)
            ? source
            : throw new InvalidOperationException("A validated sync tenant is not served by the FHIR integration.");
}
