// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// A web template <c>aqlPath</c> split into segments, used to align the nodes of two web templates. A predicate is read
/// in either name form, <c>[at0004,'Pulse Rate']</c> (this generator) or <c>[at0004 and name/value='Pulse Rate']</c>
/// (EHRbase), so both sides compare in one canonical form. A predicate in any other form is kept whole as the node id.
/// </summary>
internal sealed class OraclePath
{
    private static readonly string[] NameSeparators = [",", " and name/value="];

    private OraclePath(IReadOnlyList<OraclePathSegment> segments) => Segments = segments;

    public IReadOnlyList<OraclePathSegment> Segments { get; }

    /// <summary>Gets the path in this generator's form: <c>[node id,'name']</c> with <c>'</c> and <c>\</c> escaped by <c>\</c>.</summary>
    public string Canonical => string.Concat(Segments.Select(segment => segment.Canonical));

    /// <summary>Gets the path with every name predicate removed: the alignment key of a node.</summary>
    public string WithoutNames => string.Concat(Segments.Select(segment => (segment with { Name = null }).Canonical));

    /// <summary>Parses <paramref name="aqlPath"/>; <c>""</c> (the root) has no segments.</summary>
    public static OraclePath Parse(string aqlPath) => new([.. SplitSegments(aqlPath).Select(ParseSegment)]);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="other"/> has the same attributes and node ids and, at every
    /// segment, either the same name or a name where this path has none.
    /// </summary>
    public bool IsNarrowedBy(OraclePath other) =>
        Segments.Count == other.Segments.Count
        && Segments.Zip(other.Segments).All(pair =>
            pair.First.Attribute == pair.Second.Attribute
            && pair.First.NodeId == pair.Second.NodeId
            && (pair.First.Name is null || pair.First.Name == pair.Second.Name));

    private static List<string> SplitSegments(string aqlPath)
    {
        var segments = new List<string>();
        var start = 0;
        var inPredicate = false;
        var inQuote = false;
        for (var index = 0; index < aqlPath.Length; index++)
        {
            var character = aqlPath[index];
            if (inQuote)
            {
                index += character == '\\' ? 1 : 0;
                inQuote = character != '\'';
            }
            else if (inPredicate)
            {
                inQuote = character == '\'';
                inPredicate = character != ']';
            }
            else if (character == '[')
            {
                inPredicate = true;
            }
            else if (character == '/' && index > start)
            {
                segments.Add(aqlPath[start..index]);
                start = index;
            }
        }

        if (aqlPath.Length > start)
        {
            segments.Add(aqlPath[start..]);
        }

        return segments;
    }

    private static OraclePathSegment ParseSegment(string segment)
    {
        var open = segment.IndexOf('[', StringComparison.Ordinal);
        if (open < 0 || segment[^1] != ']')
        {
            return new OraclePathSegment(segment.TrimStart('/'), null, null);
        }

        var attribute = segment[1..open];
        var predicate = segment[(open + 1)..^1];
        foreach (var separator in NameSeparators)
        {
            var at = predicate.IndexOf(separator + "'", StringComparison.Ordinal);
            if (at > 0 && TryReadQuoted(predicate[(at + separator.Length)..], out var name))
            {
                return new OraclePathSegment(attribute, predicate[..at], name);
            }
        }

        return new OraclePathSegment(attribute, predicate, null);
    }

    // Reads a quoted string ('...' with \ escapes) that ends the text; false when it does not.
    private static bool TryReadQuoted(string text, out string value)
    {
        var builder = new StringBuilder();
        for (var index = 1; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '\\' when index + 1 < text.Length:
                    builder.Append(text[++index]);
                    break;
                case '\'':
                    value = builder.ToString();
                    return index == text.Length - 1;
                default:
                    builder.Append(text[index]);
                    break;
            }
        }

        value = string.Empty;
        return false;
    }
}
