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
/// The ids <c>$tofhir</c> gives the top-level resources it writes (ruling 9, ADR 2612 decision 10): the lower-case RFC
/// 4648 base32 text, without padding, of the SHA-256 of the request's versioned object uid, mapping name and occurrence
/// key, each as its UTF-8 bytes prefixed with their count as a 4-byte big-endian integer, so no two different triples
/// share an input. Every id is 52 characters of <c>[a-z2-7]</c>, a valid FHIR id (<c>[A-Za-z0-9\-\.]{1,64}</c>), and
/// is the same for every revision of a composition, since the versioned object uid is the version uid's object id.
/// </summary>
/// <remarks>
/// The tenant is not hashed: the uids of stored compositions are UUIDs this server mints, so two tenants' compositions
/// share a uid with negligible probability. A COMPOSITION without a uid, or with one that is not an OBJECT_VERSION_ID
/// (an inline composition can be either), gives its resources no id. No <c>fullUrl</c> is assigned, and since an id is
/// never a UUID the engine adds none, so the entries have none. Stateless and thread-safe.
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
        return request.VersionedObjectUid is { } objectUid
            ? new ResourceIdentity(Base32(Hash(objectUid, request.MappingName, request.OccurrenceKey)), FullUrl: null)
            : null;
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
