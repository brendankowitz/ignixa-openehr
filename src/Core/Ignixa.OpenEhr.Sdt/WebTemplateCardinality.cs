// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>How many of a node's children an instance may hold, when that is narrower than the children offered.</summary>
public sealed class WebTemplateCardinality
{
    internal WebTemplateCardinality(int min, int max, IEnumerable<string> ids)
    {
        Min = min;
        Max = max;
        Ids = ids.ToReadOnlyList();
    }

    /// <summary>Gets the minimum number of children.</summary>
    public int Min { get; }

    /// <summary>Gets the maximum number of children, or <c>-1</c> when unbounded.</summary>
    public int Max { get; }

    /// <summary>Gets the ids of the child nodes the cardinality counts.</summary>
    public IReadOnlyList<string> Ids { get; }
}
