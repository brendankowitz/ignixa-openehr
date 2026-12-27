// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.InteropServices;

namespace Ignixa.OpenEhr.Sdt.Formats.Construction;

/// <summary>
/// Groups items by a name, the groups in first-seen order and each group's items in input order. Each item is one probe
/// of an index from name to group (R40e C008): distinct names cost no search of the groups so far.
/// </summary>
internal static class SdtOrderedGroups
{
    public static List<(string Name, List<T> Items)> Group<T>(IReadOnlyList<T> items, Func<T, string> name, IEqualityComparer<string> comparer)
    {
        var groups = new List<(string Name, List<T> Items)>();
        var index = new Dictionary<string, int>(comparer);
        foreach (T item in items)
        {
            string key = name(item);
            ref int at = ref CollectionsMarshal.GetValueRefOrAddDefault(index, key, out bool exists);
            if (exists)
            {
                groups[at].Items.Add(item);
            }
            else
            {
                at = groups.Count;
                groups.Add((key, [item]));
            }
        }

        return groups;
    }
}
