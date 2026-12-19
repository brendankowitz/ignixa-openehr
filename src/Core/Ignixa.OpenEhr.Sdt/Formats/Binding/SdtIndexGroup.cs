// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The occurrences of one repeatable node (or one list attribute) under one parent object: how many distinct indices,
/// the highest, and where the highest was spelled, so that density is checked once all fields are bound. Call-local.
/// </summary>
internal sealed class SdtIndexGroup
{
    /// <summary>Gets the distinct indices seen.</summary>
    public int Count { get; private set; }

    /// <summary>Gets the highest index seen.</summary>
    public int Highest { get; private set; } = -1;

    /// <summary>Gets where the highest index was spelled.</summary>
    public SdtSpan HighestSpan { get; private set; }

    /// <summary>Gets the property visit that spelled the highest index.</summary>
    public int HighestOrdinal { get; private set; }

    /// <summary>Records a newly seen index.</summary>
    public void Add(int index, SdtSpan span, int ordinal)
    {
        Count++;
        if (index > Highest)
        {
            (Highest, HighestSpan, HighestOrdinal) = (index, span, ordinal);
        }
    }

    /// <summary>True when the indices are exactly 0 to <see cref="Highest"/>: no hole, starting at zero.</summary>
    public bool IsDense => Count == Highest + 1;
}
