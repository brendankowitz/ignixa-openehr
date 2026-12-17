// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Creates the collections a web template exposes. A web template is shared across threads, so its collections
/// must reject mutation even when a caller casts the read-only interface back to <see cref="IList{T}"/> or
/// <see cref="IDictionary{TKey, TValue}"/>; a bare array or <see cref="Dictionary{TKey, TValue}"/> would not.
/// </summary>
internal static class WebTemplateCollections
{
    public static ReadOnlyCollection<T> ToReadOnlyList<T>(this IEnumerable<T> source) => Array.AsReadOnly(source.ToArray());

    /// <summary>Copies <paramref name="source"/> keeping its order, which is the order the map is enumerated and written in.</summary>
    public static ReadOnlyDictionary<string, TValue> ToReadOnlyMap<TValue>(this IEnumerable<KeyValuePair<string, TValue>> source)
    {
        // A Dictionary enumerates in insertion order while nothing is removed from it, and nothing is.
        var copy = new Dictionary<string, TValue>(StringComparer.Ordinal);
        foreach (var (key, value) in source)
        {
            copy.Add(key, value);
        }

        return new ReadOnlyDictionary<string, TValue>(copy);
    }

    public static ReadOnlyCollection<T> EmptyList<T>() => EmptyListHolder<T>.Instance;

    public static ReadOnlyDictionary<string, TValue> EmptyMap<TValue>() => EmptyMapHolder<TValue>.Instance;

    private static class EmptyListHolder<T>
    {
        internal static readonly ReadOnlyCollection<T> Instance = Array.AsReadOnly(Array.Empty<T>());
    }

    private static class EmptyMapHolder<TValue>
    {
        internal static readonly ReadOnlyDictionary<string, TValue> Instance = new(new Dictionary<string, TValue>());
    }
}
