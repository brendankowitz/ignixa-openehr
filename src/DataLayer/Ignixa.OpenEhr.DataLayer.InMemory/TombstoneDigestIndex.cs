// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// A tenant's tombstone digests, resource and version digests alike (their HMAC inputs are domain-separated, so neither
/// kind can match the other), indexed by the key id they were made with. A lookup asks, per key id, for the HMACs to test
/// (one per digest kind it checks, made under that key) and tests each by membership: its cost is that many HMACs and set
/// lookups per key id, whatever the number of digests kept. Digests are only added. Not thread-safe: the tenant's lock
/// guards it.
/// </summary>
internal sealed class TombstoneDigestIndex
{
    private readonly Dictionary<string, TombstoneHmacSet> _byKeyId = new(StringComparer.Ordinal);

    /// <summary>Gets the number of times any stored HMACs were enumerated (for tests: a lookup never does).</summary>
    public int Enumerations => _byKeyId.Values.Sum(hmacs => hmacs.Enumerations);

    public void Add(SourceKeyDigest digest)
    {
        if (!_byKeyId.TryGetValue(digest.KeyId, out TombstoneHmacSet? hmacs))
        {
            hmacs = new TombstoneHmacSet();
            _byKeyId.Add(digest.KeyId, hmacs);
        }

        hmacs.Add(digest.Hmac);
    }

    /// <summary>
    /// Gets a value indicating whether, under some key id the index holds, one of the HMACs <paramref name="hmacsUnder"/>
    /// makes for that key id is stored. With nothing stored it is false and <paramref name="hmacsUnder"/> is never called
    /// (no key is needed). Otherwise it is called for every key id the index holds before anything is answered, so an
    /// exception it throws for any of them (a key id the provider no longer has) propagates even when another key id
    /// matches: a missing retained key always fails closed, never only when the lookup happens to reach it.
    /// </summary>
    public bool Matches(Func<string, IReadOnlyList<string>> hmacsUnder)
    {
        (TombstoneHmacSet Stored, IReadOnlyList<string> Probes)[] lookups =
            [.. _byKeyId.Select(entry => (entry.Value, hmacsUnder(entry.Key)))];
        return lookups.Any(lookup => lookup.Probes.Any(lookup.Stored.Contains));
    }
}
