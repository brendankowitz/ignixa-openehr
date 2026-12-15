// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The identities <c>$tofhir</c> gives the top-level resources it writes (ruling 9, ADR 2612 decision 10), both from one
/// SHA-256 of the request's versioned object uid, mapping name and occurrence key, each as its UTF-8 bytes prefixed with
/// their count as a 4-byte big-endian integer, so no two different triples share an input:
/// <list type="bullet">
/// <item>the resource <c>id</c>: the lower-case RFC 4648 base32 text of the digest, without padding, 52 characters of
/// <c>[a-z2-7]</c>, a valid FHIR id (<c>[A-Za-z0-9\-\.]{1,64}</c>);</item>
/// <item>the entry <c>fullUrl</c>: <c>urn:uuid:</c> and the lower-case hyphenated text of an RFC 9562 version 8 UUID,
/// the first 16 bytes of the digest in network order with the version nibble (the high nibble of byte 6) set to
/// <c>8</c> and the variant bits (the top two of byte 8) set to <c>10</c>; the other 122 bits are the digest's. Version
/// 8 is RFC 9562's custom layout and is what a SHA-256 name-based UUID is (RFC 9562 appendix B.2); version 5 would claim
/// SHA-1 over a namespace and name, which this is not.</item>
/// </list>
/// Both are the same for every revision of a composition, since the versioned object uid is the version uid's object id,
/// so a reference to an entry by either survives a new revision.
/// </summary>
/// <remarks>
/// The tenant is not hashed: the uids of stored compositions are UUIDs this server mints, so two tenants' compositions
/// share a uid with negligible probability. A COMPOSITION without a uid, or with one that is not an OBJECT_VERSION_ID
/// (an inline composition can be either), gives its resources neither: the provider returns null, and the engine then
/// writes the entries with neither an id nor a <c>fullUrl</c>. Stateless and thread-safe.
/// </remarks>
public static class DeterministicFhirResourceIds
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    /// <summary>
    /// The <see cref="ToFhirContext.ResourceIdProvider"/>: the identity of the resource <paramref name="request"/>
    /// describes, or null when the request has no versioned object uid.
    /// </summary>
    public static ResourceIdentity? For(ResourceIdRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.VersionedObjectUid is not { } objectUid)
        {
            return null;
        }

        byte[] digest = Hash(objectUid, request.MappingName, request.OccurrenceKey);
        return new ResourceIdentity(Base32(digest), UuidUrn(digest));
    }

    private static string UuidUrn(byte[] digest)
    {
        Span<byte> uuid = stackalloc byte[16];
        digest.AsSpan(0, uuid.Length).CopyTo(uuid);
        uuid[6] = (byte)((uuid[6] & 0x0F) | 0x80);
        uuid[8] = (byte)((uuid[8] & 0x3F) | 0x80);
        return "urn:uuid:" + new Guid(uuid, bigEndian: true).ToString("D");
    }

    private static byte[] Hash(params ReadOnlySpan<string> fields)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (string field in fields)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(field);
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        return hash.GetHashAndReset();
    }

    private static string Base32(byte[] bytes)
    {
        var text = new StringBuilder(((bytes.Length * 8) + 4) / 5);
        int buffer = 0;
        int bits = 0;
        foreach (byte value in bytes)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                text.Append(Alphabet[(buffer >> bits) & 31]);
            }
        }

        if (bits > 0)
        {
            text.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return text.ToString();
    }
}
