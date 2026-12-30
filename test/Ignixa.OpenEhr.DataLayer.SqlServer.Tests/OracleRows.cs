// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Compares Ignixa's result rows with an EHRbase capture. The comparison is exact on the data; the only normalizations are
/// the documented ones, and each is applied per case, never globally:
/// <list type="bullet">
/// <item>Numbers compare by exact decimal value. JSON <c>3.0</c>, the CLR <c>3m</c> and <c>3L</c> are one value: the
/// oracle's JSON int/real distinction and Ignixa's CLR number types are representations, not data.</item>
/// <item>Columns an <see cref="OracleCase"/> lists as instants compare as UTC instants, because EHRbase renders some
/// date-time results in the server's zone and others as stored. Both sides must carry an explicit offset.</item>
/// <item>Unordered captures (the generator sorted them) compare as multisets; ordered ones compare in sequence on the
/// case's order-key columns, with rows tying on those keys compared as a multiset.</item>
/// </list>
/// A whole value (a JSON object cell) compares structurally: property order is not data, and numbers inside it are values
/// as above. Everything else (strings, booleans, nulls, column count, row count) is compared exactly.
/// </summary>
internal static partial class OracleRows
{
    private const char CellSeparator = '\u001f';

    /// <summary>Returns the differences between <paramref name="actual"/> and <paramref name="expected"/>, or null when they agree.</summary>
    /// <param name="expected">The expected rows, already placeholder-expanded and reduced to the compared columns.</param>
    /// <param name="actual">Ignixa's rows.</param>
    /// <param name="ordered">Whether row order is part of the result.</param>
    /// <param name="orderKeys">The order-key columns; null means all.</param>
    /// <param name="instants">The columns compared as instants.</param>
    public static string? Diff(
        IReadOnlyList<IReadOnlyList<object?>> expected,
        IReadOnlyList<IReadOnlyList<object?>> actual,
        bool ordered,
        IReadOnlyList<int>? orderKeys,
        IReadOnlyList<int>? instants)
    {
        if (expected.Count != actual.Count)
        {
            return $"expected {expected.Count} rows but Ignixa returned {actual.Count}.\nexpected:\n{Render(expected)}\nactual:\n{Render(actual)}";
        }

        List<string[]> want = [.. expected.Select(r => Canonical(r, instants))];
        List<string[]> got = [.. actual.Select(r => Canonical(r, instants))];
        if (want.Any(r => r.Length != want[0].Length) || got.Any(r => r.Length != want[0].Length))
        {
            return $"row widths differ.\nexpected:\n{Render(expected)}\nactual:\n{Render(actual)}";
        }

        bool equal = ordered ? SameInOrder(want, got, orderKeys) : SameMultiset(want, got);
        return equal ? null : $"rows differ (ordered: {ordered}).\nexpected:\n{Render(expected)}\nactual:\n{Render(actual)}";
    }

    /// <summary>Converts a capture's JSON cell to the CLR value the comparison treats like Ignixa's.</summary>
    public static object? FromJson(JsonElement cell) => cell.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => cell.GetString(),
        JsonValueKind.Number => cell.GetDecimal(),
        _ => cell.Clone(),
    };

    private static bool SameMultiset(List<string[]> want, List<string[]> got) =>
        Sorted(want).SequenceEqual(Sorted(got), StringComparer.Ordinal);

    private static bool SameInOrder(List<string[]> want, List<string[]> got, IReadOnlyList<int>? keys)
    {
        string Key(string[] row) => string.Join(CellSeparator, keys is null ? row : keys.Select(k => row[k]));

        if (!want.Select(Key).SequenceEqual(got.Select(Key), StringComparer.Ordinal))
        {
            return false;
        }

        // The key sequences are equal, so the rows tying on a key occupy the same positions on both sides.
        for (int start = 0; start < want.Count;)
        {
            int end = start + 1;
            while (end < want.Count && Key(want[end]) == Key(want[start]))
            {
                end++;
            }

            if (!SameMultiset(want[start..end], got[start..end]))
            {
                return false;
            }

            start = end;
        }

        return true;
    }

    private static IEnumerable<string> Sorted(List<string[]> rows) =>
        rows.Select(r => string.Join(CellSeparator, r)).Order(StringComparer.Ordinal);

    private static string[] Canonical(IReadOnlyList<object?> row, IReadOnlyList<int>? instants) =>
        [.. row.Select((cell, column) => Canonical(cell, instants?.Contains(column) == true))];

    private static string Canonical(object? cell, bool instant) => cell switch
    {
        null => "z",
        bool b => b ? "b:true" : "b:false",
        string s when instant => InstantText(s),
        string s => "s:" + s,
        long or int or short or byte => "n:" + Normalize(Convert.ToDecimal(cell, CultureInfo.InvariantCulture)),
        decimal d => "n:" + Normalize(d),
        // By its shortest text: from .NET 11 a conversion keeps the exact binary value (12.34 becomes 12.33999...).
        double d => "n:" + Normalize(decimal.Parse(d.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture)),
        JsonElement json => "j:" + CanonicalJson(json),
        AqlJsonObject json => "j:" + CanonicalJson(Parse(json)),
        _ => throw new InvalidOperationException($"Unexpected result cell type {cell.GetType()}."),
    };

    private static JsonElement Parse(AqlJsonObject json)
    {
        using JsonDocument document = JsonDocument.Parse(AqlTestData.TextOf(json));
        return document.RootElement.Clone();
    }

    // Dividing by 1.000...0m strips trailing zeros, so 150.0 and 150 render the same.
    private static string Normalize(decimal value) =>
        (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    // A whole value: object properties are unordered and numbers are values, exactly as for scalar cells; everything else is exact.
    private static string CanonicalJson(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Name) + ":" + CanonicalJson(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(CanonicalJson)) + "]",
        JsonValueKind.String => JsonSerializer.Serialize(value.GetString()),
        JsonValueKind.Number => Normalize(value.GetDecimal()),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => throw new InvalidOperationException($"Unexpected JSON value kind {value.ValueKind}."),
    };

    private static string InstantText(string text) =>
        ExplicitOffset().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset instant)
            ? "t:" + instant.UtcTicks.ToString(CultureInfo.InvariantCulture)
            : "unzoned:" + text;

    private static string Render(IReadOnlyList<IReadOnlyList<object?>> rows) =>
        string.Join('\n', rows.Select(r => "  [" + string.Join(", ", r.Select(c => c is null ? "null" : c is string s ? "\"" + s + "\"" : c is AqlJsonObject json ? AqlTestData.TextOf(json) : Convert.ToString(c, CultureInfo.InvariantCulture))) + "]"));

    [GeneratedRegex(@"(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex ExplicitOffset();
}
