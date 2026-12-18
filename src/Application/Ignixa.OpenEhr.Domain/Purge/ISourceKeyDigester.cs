// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// Turns a source resource key into the keyed digest a tombstone keeps (<see cref="SourceKeyDigest"/>), and matches a key
/// against a kept digest. The application and every store that implements <see cref="IPhysicalDelete"/> use the same
/// instance (the store receives it on construction), so they agree on which key has which digest; the definition is
/// <see cref="HmacSourceKeyDigester"/>. A digest never depends on the source version, so every version of a purged
/// source resource matches. Implementations are singletons and must be thread-safe.
/// </summary>
public interface ISourceKeyDigester
{
    /// <summary>
    /// Returns the id of the tenant's current purge key, or null when the tenant has none. A store takes it once per
    /// physical delete, as the key snapshot every digest of that delete is made with
    /// (<see cref="Digest(TenantId, SourceResourceKey, string)"/>), so a key rotation during the delete never splits its
    /// digests across keys.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    string? CurrentKeyId(TenantId tenantId);

    /// <summary>Digests <paramref name="key"/> with the tenant's current purge key.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">The tenant has no current purge key.</exception>
    SourceKeyDigest Digest(TenantId tenantId, SourceResourceKey key);

    /// <summary>Digests <paramref name="key"/> with the tenant's purge key <paramref name="keyId"/> (current or retained).</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="keyId"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">The tenant has no key with that id.</exception>
    SourceKeyDigest Digest(TenantId tenantId, SourceResourceKey key, string keyId);

    /// <summary>
    /// Digests one version of a source resource with the tenant's purge key <paramref name="keyId"/>: a version digest,
    /// domain-separated from the resource digest of <see cref="Digest(TenantId, SourceResourceKey, string)"/> (another label
    /// in the HMAC input), so the two kinds never match each other.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="keyId"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">The tenant has no key with that id.</exception>
    SourceKeyDigest Digest(TenantId tenantId, SourceVersionKey key, string keyId);

    /// <summary>
    /// Gets a value indicating whether <paramref name="digest"/> is the digest of <paramref name="key"/> in the tenant,
    /// made with the key the digest names (so a digest kept from before a key rotation still matches).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="digest"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">The tenant has no key with the digest's key id.</exception>
    bool Matches(TenantId tenantId, SourceResourceKey key, SourceKeyDigest digest);
}
