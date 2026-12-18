// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// A keyed digest of a source resource key (<see cref="Ingestion.SourceResourceKey"/>) that a tombstone keeps instead
/// of the raw identifiers (ADR 2613, decision 3): <see cref="ISourceKeyDigester"/> makes it with the tenant's purge key
/// <see cref="KeyId"/>, so it can be matched again after the key has rotated.
/// </summary>
public sealed record SourceKeyDigest
{
    /// <summary>Initializes a new instance of the <see cref="SourceKeyDigest"/> class.</summary>
    /// <param name="keyId">The id of the purge key the digest was made with (<see cref="PurgeKey.IsValidKeyId"/>).</param>
    /// <param name="hmac">The HMAC-SHA256: 64 lower-case hexadecimal digits.</param>
    /// <exception cref="ArgumentException">A part is null or not in its form.</exception>
    public SourceKeyDigest(string keyId, string hmac)
    {
        PurgeKey.ThrowIfInvalidKeyId(keyId);
        if (hmac is null || hmac.Length != 64 || !hmac.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException("The HMAC is not 64 lower-case hexadecimal digits.", nameof(hmac));
        }

        KeyId = keyId;
        Hmac = hmac;
    }

    /// <summary>Gets the id of the purge key the digest was made with.</summary>
    public string KeyId { get; }

    /// <summary>Gets the HMAC-SHA256 as 64 lower-case hexadecimal digits.</summary>
    public string Hmac { get; }
}
