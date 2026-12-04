// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A constraint on a <c>DV_ORDINAL</c> (openEHR profile <c>C_DV_ORDINAL</c>).</summary>
public sealed class CDvOrdinal : CObject
{
    internal CDvOrdinal(string rmTypeName, string? nodeId, Interval<int> occurrences, IReadOnlyList<Ordinal> list, Ordinal? assumedValue)
        : base(rmTypeName, nodeId, occurrences, [])
    {
        List = list;
        AssumedValue = assumedValue;
    }

    /// <summary>Gets the allowed ordinals, in document order; empty when unconstrained.</summary>
    public IReadOnlyList<Ordinal> List { get; }

    /// <summary>Gets the assumed value, or <see langword="null"/>.</summary>
    public Ordinal? AssumedValue { get; }
}
