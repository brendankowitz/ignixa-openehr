// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// How many engine issues the conversions one run committed reported, by issue category: keyed by the F130 category
/// codes alone (<c>configuration</c>, <c>source-data</c>, <c>limit</c>, <c>unclassified</c>, the codes of the
/// <c>$commit</c> and <c>$toopenehr</c> issue category extension), each count positive, in ordinal key order; a category
/// without an issue has no key. Nothing else of an issue is held (no code, message, path or source value). Immutable;
/// compared by its keys and counts.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1710:Identifiers should have correct suffix",
    Justification = "Named for what it counts, like FhirSyncCounts; it is a read-only dictionary so that its keys are the F130 category codes.")]
public sealed class FhirSyncIssueCategories : IReadOnlyDictionary<string, int>, IEquatable<FhirSyncIssueCategories>
{
    private readonly ImmutableSortedDictionary<string, int> _counts;

    private FhirSyncIssueCategories(ImmutableSortedDictionary<string, int> counts) => _counts = counts;

    /// <summary>Gets the categories of a run that committed no issue.</summary>
    public static FhirSyncIssueCategories None { get; } = new(ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal));

    /// <inheritdoc />
    public int Count => _counts.Count;

    /// <inheritdoc />
    public IEnumerable<string> Keys => _counts.Keys;

    /// <inheritdoc />
    public IEnumerable<int> Values => _counts.Values;

    /// <inheritdoc />
    public int this[string key] => _counts[key];

    /// <summary>Returns these categories with <paramref name="count"/> more issues of <paramref name="category"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="count"/> is not positive, or <paramref name="category"/> is not a defined category.
    /// </exception>
    public FhirSyncIssueCategories Add(FhirConnectIssueCategory category, int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        string code = FhirConnectParametersJson.CategoryCode(category);
        return new(_counts.SetItem(code, checked(_counts.GetValueOrDefault(code) + count)));
    }

    /// <inheritdoc />
    public bool ContainsKey(string key) => _counts.ContainsKey(key);

    /// <inheritdoc />
    public bool TryGetValue(string key, out int value) => _counts.TryGetValue(key, out value);

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, int>> GetEnumerator() => _counts.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    public bool Equals(FhirSyncIssueCategories? other) =>
        other is not null && _counts.Count == other._counts.Count && _counts.All(pair => other._counts.TryGetValue(pair.Key, out int count) && count == pair.Value);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FhirSyncIssueCategories);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (KeyValuePair<string, int> pair in _counts)
        {
            hash.Add(pair.Key, StringComparer.Ordinal);
            hash.Add(pair.Value);
        }

        return hash.ToHashCode();
    }

    /// <summary>Returns the counts as <c>code=count</c> pairs in key order, for diagnostics.</summary>
    public override string ToString() => string.Join(", ", _counts.Select(pair => $"{pair.Key}={pair.Value}"));
}
