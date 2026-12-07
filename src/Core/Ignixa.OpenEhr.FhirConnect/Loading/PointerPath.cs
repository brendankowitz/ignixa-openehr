// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// A JSON Pointer kept as a parent chain of segments. Creating a child is O(1) and shares the
/// ancestors, so a long key over many descendants costs its length once; the pointer text is
/// rendered only when a diagnostic needs it.
/// </summary>
internal sealed class PointerPath
{
    private readonly PointerPath? _parent;
    private readonly string? _key;
    private readonly int _index;

    private PointerPath(PointerPath? parent, string? key, int index)
    {
        _parent = parent;
        _key = key;
        _index = index;
    }

    public static PointerPath Root { get; } = new(null, null, -1);

    public PointerPath Property(string key) => new(this, key, -1);

    public PointerPath Item(int index) => new(this, null, index);

    /// <summary>Renders the RFC 6901 pointer text (empty for the root).</summary>
    public override string ToString()
    {
        var chain = new List<PointerPath>();
        for (var current = this; current._parent is not null; current = current._parent)
        {
            chain.Add(current);
        }

        var pointer = new StringBuilder();
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            pointer.Append('/');
            if (chain[i]._key is { } key)
            {
                pointer.Append(key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal));
            }
            else
            {
                pointer.Append(chain[i]._index.ToString(CultureInfo.InvariantCulture));
            }
        }

        return pointer.ToString();
    }
}
