// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Orders <see cref="Ordinal"/> rows by value, then terminology id, then code, the last two by ordinal
/// string comparison. It is consistent with <see cref="Ordinal"/> record equality: it returns zero exactly
/// when the value, terminology id and code are all equal.
/// </summary>
internal sealed class OrdinalRowComparer : IComparer<Ordinal>
{
    public static OrdinalRowComparer Instance { get; } = new();

    public int Compare(Ordinal? x, Ordinal? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null || y is null)
        {
            return x is null ? -1 : 1;
        }

        var byValue = x.Value.CompareTo(y.Value);
        if (byValue != 0)
        {
            return byValue;
        }

        var byTerminology = string.CompareOrdinal(x.Symbol.TerminologyId, y.Symbol.TerminologyId);
        return byTerminology != 0 ? byTerminology : string.CompareOrdinal(x.Symbol.CodeString, y.Symbol.CodeString);
    }
}
