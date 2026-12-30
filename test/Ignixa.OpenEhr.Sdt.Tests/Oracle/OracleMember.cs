// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// The location of a difference inside a node (or the document): property names and keys, written
/// <c>inputs[code].list[433].label</c>. Keys select an input by suffix (<c>[]</c> for none), a list item by value and a map
/// entry by key. Pseudo members start with <c>#</c>: <c>#node</c> (the node itself), <c>#parent</c>,
/// <c>#children-order</c> and <c>#order</c> (of a keyed array).
/// </summary>
internal sealed partial class OracleMember : IEquatable<OracleMember>
{
    private readonly ImmutableArray<(string Text, bool IsKey)> _tokens;

    private OracleMember(ImmutableArray<(string Text, bool IsKey)> tokens) => _tokens = tokens;

    public static OracleMember Root { get; } = new([]);

    /// <summary>Gets the last property name, or <see langword="null"/> when the member ends with a key or is the root.</summary>
    public string? LastProperty => _tokens is [.., (var text, false)] ? text : null;

    /// <summary>Gets the keys of the member in order, such as <c>code</c> and <c>433</c> for <c>inputs[code].list[433].label</c>.</summary>
    public IReadOnlyList<string> Keys => [.. _tokens.Where(token => token.IsKey).Select(token => token.Text)];

    public OracleMember Property(string name) => new(_tokens.Add((name, false)));

    public OracleMember Key(string key) => new(_tokens.Add((key, true)));

    /// <summary>
    /// Returns <see langword="true"/> when the member matches <paramref name="pattern"/>, which has the same form with
    /// <c>[*]</c> for any key, such as <c>inputs[*].list[*].label</c>.
    /// </summary>
    /// <exception cref="FormatException"><paramref name="pattern"/> is not a member pattern.</exception>
    public bool Matches(string pattern)
    {
        var tokens = ParsePattern(pattern);
        return tokens.Count == _tokens.Length
            && tokens.Zip(_tokens).All(pair => pair.First.IsKey == pair.Second.IsKey
                && (pair.First.Text == pair.Second.Text || (pair.First.IsKey && pair.First.Text == "*")));
    }

    /// <summary>Checks that <paramref name="pattern"/> is a member pattern.</summary>
    /// <exception cref="FormatException"><paramref name="pattern"/> is not a member pattern.</exception>
    public static void Validate(string pattern) => ParsePattern(pattern);

    public bool Equals(OracleMember? other) => other is not null && _tokens.SequenceEqual(other._tokens);

    public override bool Equals(object? obj) => Equals(obj as OracleMember);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString()
    {
        var builder = new StringBuilder();
        foreach (var (text, isKey) in _tokens)
        {
            builder.Append(isKey ? $"[{text}]" : builder.Length == 0 ? text : "." + text);
        }

        return builder.ToString();
    }

    private static List<(string Text, bool IsKey)> ParsePattern(string pattern)
    {
        var tokens = new List<(string Text, bool IsKey)>();
        var position = 0;
        foreach (Match match in PatternToken().Matches(pattern))
        {
            if (match.Index != position || (match.Value.StartsWith('.', StringComparison.Ordinal) && tokens.Count == 0))
            {
                break;
            }

            tokens.Add(match.Groups["key"].Success ? (match.Groups["key"].Value, true) : (match.Groups["property"].Value, false));
            position += match.Length;
        }

        return position == pattern.Length && tokens.Count > 0
            ? tokens
            : throw new FormatException($"'{pattern}' is not a member pattern (properties separated by '.', keys in '[]', '[*]' for any key).");
    }

    [GeneratedRegex(@"\.?(?<property>[#A-Za-z][A-Za-z0-9_-]*)|\[(?<key>[^\]]*)\]")]
    private static partial Regex PatternToken();
}
