// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The enumeration of a parsed exact-membership list: read-only, in document order, and indexed once at
/// parse time so that each validated value costs one lookup rather than a scan of every entry.
/// Duplicates and empty entries are kept in the list and are members like any other.
/// </summary>
/// <remarks>
/// Without an ordering the index is a hash set under the default equality of <typeparamref name="T"/>
/// (ordinal for strings). With an ordering the index is a private sorted copy searched by binary
/// search, so a lookup needs at most <c>floor(log2(n)) + 1</c> comparisons whatever the entries are.
/// The ordering must return zero exactly when the default equality holds; the list the caller sees is
/// never reordered.
/// </remarks>
internal sealed class IndexedList<T> : ReadOnlyCollection<T>
{
    private readonly Func<T, bool> _contains;

    public IndexedList(IEnumerable<T> entries, IComparer<T>? ordering = null)
        : base(entries.ToArray())
    {
        if (ordering is null)
        {
            var members = new HashSet<T>(Items);
            _contains = members.Contains;
        }
        else
        {
            var sorted = Items.ToArray();
            Array.Sort(sorted, ordering);
            _contains = value => Array.BinarySearch(sorted, value, ordering) >= 0;
            IsOrdered = true;
        }
    }

    internal bool IsOrdered { get; }

    /// <summary>Returns whether <paramref name="value"/> equals an entry.</summary>
    public bool ContainsMember(T value) => _contains(value);
}
