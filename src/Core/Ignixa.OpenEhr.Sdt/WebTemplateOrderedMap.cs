// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// A read-only map with an explicit order: enumeration, <see cref="Keys"/> and <see cref="Values"/> follow the
/// order of the source pairs. Design B makes the order of localized names, labels and term bindings observable,
/// so it must not depend on how a hash table happens to enumerate. It is not castable to a mutable dictionary.
/// </summary>
/// <typeparam name="TValue">The value type; keys are strings compared ordinally.</typeparam>
internal sealed class WebTemplateOrderedMap<TValue> : IReadOnlyDictionary<string, TValue>
{
    private readonly KeyValuePair<string, TValue>[] _pairs;
    private readonly Dictionary<string, int> _positions;

    /// <summary>Copies <paramref name="source"/> keeping its order.</summary>
    /// <exception cref="ArgumentException"><paramref name="source"/> repeats a key.</exception>
    public WebTemplateOrderedMap(IEnumerable<KeyValuePair<string, TValue>> source)
    {
        _pairs = source.ToArray();
        _positions = new Dictionary<string, int>(_pairs.Length, StringComparer.Ordinal);
        for (var index = 0; index < _pairs.Length; index++)
        {
            _positions.Add(_pairs[index].Key, index);
        }
    }

    public int Count => _pairs.Length;

    public IEnumerable<string> Keys => _pairs.Select(pair => pair.Key);

    public IEnumerable<TValue> Values => _pairs.Select(pair => pair.Value);

    public TValue this[string key] => _pairs[_positions[key]].Value;

    public bool ContainsKey(string key) => _positions.ContainsKey(key);

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out TValue value)
    {
        if (_positions.TryGetValue(key, out var index))
        {
            value = _pairs[index].Value;
            return true;
        }

        value = default;
        return false;
    }

    public IEnumerator<KeyValuePair<string, TValue>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, TValue>>)_pairs).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
