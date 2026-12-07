// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Orders <see cref="MergeTree"/> position keys (list, slot pairs from the top level down) lexicographically, so that
/// a shorter key (an ancestor) comes before the keys below it: the order of a pre-order walk.
/// </summary>
internal sealed class TreeKeyComparer : IComparer<List<int>>
{
    public static TreeKeyComparer Instance { get; } = new();

    public int Compare(List<int>? x, List<int>? y)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        for (var i = 0; i < Math.Min(x.Count, y.Count); i++)
        {
            if (x[i] != y[i])
            {
                return x[i].CompareTo(y[i]);
            }
        }

        return x.Count.CompareTo(y.Count);
    }
}
