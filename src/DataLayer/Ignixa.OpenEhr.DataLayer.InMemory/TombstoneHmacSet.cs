// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// The tombstone HMACs kept under one purge key id (<see cref="TombstoneDigestIndex"/>). A lookup is a membership test;
/// <see cref="Enumerations"/> counts every walk of the stored HMACs, which no lookup may make (a test pins it at zero), so
/// a lookup's cost never grows with the digests kept. Not thread-safe: the tenant's lock guards it.
/// </summary>
internal sealed class TombstoneHmacSet : IEnumerable<string>
{
    private readonly HashSet<string> _hmacs = new(StringComparer.Ordinal);

    /// <summary>Gets the number of times the stored HMACs were enumerated.</summary>
    public int Enumerations { get; private set; }

    public void Add(string hmac) => _hmacs.Add(hmac);

    public bool Contains(string hmac) => _hmacs.Contains(hmac);

    public IEnumerator<string> GetEnumerator()
    {
        Enumerations++;
        return _hmacs.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
