// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Selects the <see cref="Value"/>-th (one-based) of a parent's children that pass the segment's other
/// predicates. It is always the segment's last predicate and alone in its brackets, as in <c>[at0001][2]</c>.
/// </summary>
public sealed class PositionPredicate : ArchetypePathPredicate
{
    internal PositionPredicate(int value, ArchetypePathSpan span)
        : base(span)
    {
        Value = value;
    }

    /// <summary>The one-based position; always at least 1.</summary>
    public int Value { get; }

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
