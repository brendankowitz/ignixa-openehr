// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The default <see cref="ITenantCodeMembershipRegistry"/>: the providers given at composition (startup), copied at
/// construction and never changed, so a tenant's provider is pinned for the process. No provider ships with the server;
/// <see cref="OpenEhrApplicationModule"/> registers an empty registry unless the host registers its own, so every tenant
/// is validated fail-closed until the host supplies one. Thread-safe (immutable).
/// </summary>
public sealed class TenantCodeMembershipRegistry : ITenantCodeMembershipRegistry
{
    private readonly FrozenDictionary<TenantId, ICodeReferenceMembership> _providers;

    /// <summary>Initializes a new instance of the <see cref="TenantCodeMembershipRegistry"/> class with no provider for any tenant.</summary>
    public TenantCodeMembershipRegistry()
        : this(new Dictionary<TenantId, ICodeReferenceMembership>())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TenantCodeMembershipRegistry"/> class pinning <paramref name="providers"/>.</summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="providers"/> has a provider for the reserved tenant 0 (the default <see cref="TenantId"/>), or a
    /// null provider.
    /// </exception>
    public TenantCodeMembershipRegistry(IReadOnlyDictionary<TenantId, ICodeReferenceMembership> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        foreach ((TenantId tenantId, ICodeReferenceMembership provider) in providers)
        {
            if (tenantId.IsDefault)
            {
                throw new ArgumentException("Tenant 0 is reserved and cannot have a code membership provider.", nameof(providers));
            }

            if (provider is null)
            {
                throw new ArgumentException("A tenant's code membership provider must not be null.", nameof(providers));
            }
        }

        _providers = providers.ToFrozenDictionary();
    }

    /// <inheritdoc />
    public bool TryGet(TenantId tenantId, [NotNullWhen(true)] out ICodeReferenceMembership? provider) =>
        _providers.TryGetValue(tenantId, out provider);
}
