// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// The one definition of a source key digest (<see cref="ISourceKeyDigester"/>): HMAC-SHA256, with the tenant's
/// <see cref="PurgeKey"/>, over the parts <c>ignixa-openehr/purge-source-key/v1</c> (the domain separation tag), the
/// tenant number in invariant decimal, the source endpoint, the resource type and the logical id, each written as its
/// strict UTF-8 byte count (32-bit big-endian) followed by those bytes, so no two different keys share a message; the
/// digest is 64 lower-case hexadecimal digits labelled with the key's id. The source version is not part of it. A version
/// digest is the same construction over <c>ignixa-openehr/purge-source-version/v1</c>, the tenant, the endpoint, the
/// resource type, the logical id and the version id, so it never equals a resource digest. Stateless
/// apart from its <see cref="IPurgeKeyProvider"/>, so it is thread-safe when the provider is.
/// </summary>
public sealed class HmacSourceKeyDigester : ISourceKeyDigester
{
    private const string DomainTag = "ignixa-openehr/purge-source-key/v1";
    private const string VersionDomainTag = "ignixa-openehr/purge-source-version/v1";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IPurgeKeyProvider _keys;

    /// <summary>Initializes a new instance of the <see cref="HmacSourceKeyDigester"/> class.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="keys"/> is null.</exception>
    public HmacSourceKeyDigester(IPurgeKeyProvider keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _keys = keys;
    }

    /// <inheritdoc />
    public string? CurrentKeyId(TenantId tenantId)
    {
        TenantId.ThrowIfDefault(tenantId);
        return _keys.GetCurrentKey(tenantId)?.KeyId;
    }

    /// <inheritdoc />
    /// <exception cref="EncoderFallbackException">A part of <paramref name="key"/> has an unpaired surrogate, which no UTF-8 encodes.</exception>
    public SourceKeyDigest Digest(TenantId tenantId, SourceResourceKey key)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(key);
        PurgeKey current = _keys.GetCurrentKey(tenantId)
            ?? throw new PurgeKeyUnavailableException("The tenant has no purge key configured.");
        return Compute(current, tenantId, key);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The provider answered a key with another id than the one asked for.</exception>
    /// <exception cref="EncoderFallbackException">A part of <paramref name="key"/> has an unpaired surrogate, which no UTF-8 encodes.</exception>
    public SourceKeyDigest Digest(TenantId tenantId, SourceResourceKey key, string keyId)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(keyId);
        return Compute(Retained(tenantId, keyId), tenantId, key);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The provider answered a key with another id than the one asked for.</exception>
    /// <exception cref="EncoderFallbackException">A part of <paramref name="key"/> has an unpaired surrogate, which no UTF-8 encodes.</exception>
    public SourceKeyDigest Digest(TenantId tenantId, SourceVersionKey key, string keyId)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(keyId);
        PurgeKey retained = Retained(tenantId, keyId);
        SourceResourceKey resource = key.Resource;
        byte[] message = Message(
            VersionDomainTag,
            tenantId.Value.ToString(CultureInfo.InvariantCulture),
            resource.SourceEndpoint,
            resource.ResourceType,
            resource.LogicalId,
            key.VersionId);
        return new SourceKeyDigest(retained.KeyId, Convert.ToHexStringLower(HMACSHA256.HashData(retained.Material, message)));
    }

    /// <inheritdoc />
    public bool Matches(TenantId tenantId, SourceResourceKey key, SourceKeyDigest digest)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(digest);
        SourceKeyDigest expected = Digest(tenantId, key, digest.KeyId);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected.Hmac), Encoding.ASCII.GetBytes(digest.Hmac));
    }

    private PurgeKey Retained(TenantId tenantId, string keyId)
    {
        PurgeKey retained = _keys.FindKey(tenantId, keyId)
            ?? throw new PurgeKeyUnavailableException("The purge key a source key digest names is no longer available.");

        // The provider is the host's: a key under another id would label a digest with the wrong key and never match.
        if (!string.Equals(retained.KeyId, keyId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The purge key provider answered a key with another id than the one asked for.");
        }

        return retained;
    }

    private static SourceKeyDigest Compute(PurgeKey purgeKey, TenantId tenantId, SourceResourceKey key)
    {
        byte[] message = Message(
            DomainTag, tenantId.Value.ToString(CultureInfo.InvariantCulture), key.SourceEndpoint, key.ResourceType, key.LogicalId);
        return new SourceKeyDigest(purgeKey.KeyId, Convert.ToHexStringLower(HMACSHA256.HashData(purgeKey.Material, message)));
    }

    private static byte[] Message(params string[] parts)
    {
        byte[][] encoded = [.. parts.Select(StrictUtf8.GetBytes)];
        byte[] message = new byte[encoded.Sum(bytes => sizeof(uint) + bytes.Length)];
        int offset = 0;
        foreach (byte[] bytes in encoded)
        {
            BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(offset), (uint)bytes.Length);
            bytes.CopyTo(message, offset + sizeof(uint));
            offset += sizeof(uint) + bytes.Length;
        }

        return message;
    }
}
