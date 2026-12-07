// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.ObjectModel;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Creates the collections a parsed template exposes. A parsed template is shared across threads, so its
/// collections must reject mutation even when a caller casts the read-only interface back to
/// <see cref="IList{T}"/> or <see cref="IDictionary{TKey, TValue}"/>; a bare array or
/// <see cref="Dictionary{TKey, TValue}"/> would not.
/// </summary>
internal static class ReadOnlyCollections
{
    public static ReadOnlyCollection<T> ToReadOnlyList<T>(this IEnumerable<T> source) => Array.AsReadOnly(source.ToArray());

    public static FrozenDictionary<string, TValue> ToReadOnlyDictionary<TValue>(this IEnumerable<KeyValuePair<string, TValue>> source) =>
        source.ToFrozenDictionary(StringComparer.Ordinal);
}
