// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// Supplies each tenant's purge keys (<see cref="PurgeKey"/>) to <see cref="HmacSourceKeyDigester"/>: the current key new
/// digests are made with, and every retained key a kept digest may name. The host owns it, since it holds secrets (a
/// key vault, a protected configuration); the application registers <see cref="NoPurgeKeys"/> unless the host registers
/// its own. Implementations are singletons and must be thread-safe, and must never log key material.
/// </summary>
/// <remarks>
/// A key that labels a digest a store keeps must stay retained (<see cref="FindKey"/>) for as long as the store keeps
/// the digest: a store that cannot rebuild a digest under its key fails closed
/// (<see cref="PurgeKeyUnavailableException"/>) rather than letting a purged source back in.
/// </remarks>
public interface IPurgeKeyProvider
{
    /// <summary>Returns the key new digests of the tenant are made with, or null when the tenant has none configured.</summary>
    /// <param name="tenantId">The tenant.</param>
    PurgeKey? GetCurrentKey(TenantId tenantId);

    /// <summary>
    /// Returns the tenant's key with the id <paramref name="keyId"/> (the current one or a retained earlier one), or null
    /// when the provider no longer has it.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="keyId">The key id a digest names.</param>
    PurgeKey? FindKey(TenantId tenantId, string keyId);
}
