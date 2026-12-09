// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The enumeration of a parsed <c>C_STRING</c>: read-only, in document order, and indexed once at parse
/// time so that each validated value costs one ordinal hash lookup rather than a scan of every entry.
/// Duplicates and empty entries are kept in the list and are members like any other.
/// </summary>
internal sealed class OrdinalStringList : ReadOnlyCollection<string>
{
    private readonly HashSet<string> _members;

    public OrdinalStringList(IEnumerable<string> entries)
        : base(entries.ToArray())
    {
        _members = new HashSet<string>(Items, StringComparer.Ordinal);
    }

    /// <summary>Returns whether <paramref name="value"/> equals an entry by ordinal comparison.</summary>
    public bool ContainsOrdinal(string value) => _members.Contains(value);
}
