// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The enumeration of a parsed exact-membership list: read-only, in document order, and indexed once at
/// parse time so that each validated value costs one hash lookup rather than a scan of every entry.
/// Duplicates and empty entries are kept in the list and are members like any other. Entries use the
/// default equality of <typeparamref name="T"/>: ordinal for strings, value equality for records, and
/// <see cref="double.Equals(double)"/> for reals (so <c>-0.0</c> equals <c>0.0</c>).
/// </summary>
internal sealed class IndexedList<T> : ReadOnlyCollection<T>
{
    private readonly HashSet<T> _members;

    public IndexedList(IEnumerable<T> entries)
        : base(entries.ToArray())
    {
        _members = [.. Items];
    }

    /// <summary>Returns whether <paramref name="value"/> equals an entry.</summary>
    public bool ContainsMember(T value) => _members.Contains(value);
}
