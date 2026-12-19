// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// One tenant's secret HMAC key for <see cref="HmacSourceKeyDigester"/>, with the id its digests are labelled with
/// (<see cref="SourceKeyDigest.KeyId"/>). The key material is copied on construction, readable only inside the Domain,
/// and never printed: <see cref="ToString"/> names the key id alone.
/// </summary>
public sealed class PurgeKey
{
    /// <summary>The fewest bytes of key material: the output length of SHA-256 (RFC 2104's recommended minimum).</summary>
    public const int MinKeyBytes = 32;

    /// <summary>The most characters of a key id.</summary>
    public const int MaxKeyIdLength = 64;

    private readonly byte[] _material;

    /// <summary>Initializes a new instance of the <see cref="PurgeKey"/> class.</summary>
    /// <param name="keyId">The key id (<see cref="IsValidKeyId"/>), stable for as long as digests made with it are kept.</param>
    /// <param name="material">The secret key material, at least <see cref="MinKeyBytes"/> bytes; copied.</param>
    /// <exception cref="ArgumentException"><paramref name="keyId"/> is null or not valid, or <paramref name="material"/> is too short.</exception>
    public PurgeKey(string keyId, ReadOnlySpan<byte> material)
    {
        ThrowIfInvalidKeyId(keyId);
        if (material.Length < MinKeyBytes)
        {
            throw new ArgumentException($"A purge key has at least {MinKeyBytes} bytes.", nameof(material));
        }

        KeyId = keyId;
        _material = material.ToArray();
    }

    /// <summary>Gets the key id.</summary>
    public string KeyId { get; }

    /// <summary>Gets the key material.</summary>
    internal ReadOnlySpan<byte> Material => _material;

    /// <summary>
    /// Gets a value indicating whether <paramref name="keyId"/> may be a key id: 1 to <see cref="MaxKeyIdLength"/> ASCII
    /// letters, digits, <c>.</c>, <c>_</c>, <c>-</c> or <c>:</c>.
    /// </summary>
    public static bool IsValidKeyId([NotNullWhen(true)] string? keyId) =>
        keyId is { Length: > 0 and <= MaxKeyIdLength }
        && keyId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':');

    /// <inheritdoc />
    public override string ToString() => $"PurgeKey {KeyId}";

    /// <summary>Throws unless <paramref name="keyId"/> is a valid key id (<see cref="IsValidKeyId"/>).</summary>
    internal static void ThrowIfInvalidKeyId(string? keyId)
    {
        if (!IsValidKeyId(keyId))
        {
            throw new ArgumentException("The purge key id is not valid.", nameof(keyId));
        }
    }
}
