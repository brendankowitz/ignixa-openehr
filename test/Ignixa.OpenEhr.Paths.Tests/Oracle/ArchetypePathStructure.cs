// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// A canonical, line-based dump of every public member of an <see cref="ArchetypePathParseResult"/>: the
/// result shape, the path flags, every segment and predicate with its concrete type, value and span, the
/// segment's typed accessors as indexes into its predicates (by reference), and the complete issue tuples.
/// Members that the shared AST types compute from these (<c>Span.End</c>, the <c>ToString</c> overrides) are
/// omitted. Two parses are structurally equal exactly when their dumps are equal. Text is escaped to ASCII, so
/// dumps of lone surrogates and control characters survive as C# source.
/// <para>
/// <c>New-LegacyPathStructures.ps1</c> also compiles this file, unchanged, against the legacy parser, so it uses
/// only the public API and the base class library.
/// </para>
/// </summary>
internal static class ArchetypePathStructure
{
    /// <summary>Dumps with more lines than this are recorded by <see cref="Fingerprint"/>.</summary>
    public const int MaxInlineLines = 200;

    public static string Canonical(string input, ArchetypePathParseResult result)
    {
        var lines = new List<string>
        {
            $"Input Length={Number(input.Length)} Sha256={Digest(input)}",
            $"Result IsSuccess={result.IsSuccess} Issues={(result.Issues.IsDefault ? "default" : Number(result.Issues.Length))}",
        };

        if (result.Path is { } path)
        {
            lines.Add(
                $"Path IsAbsolute={path.IsAbsolute} IsRoot={path.IsRoot} TextEqualsInput={path.Text == input} Segments={Number(path.Segments.Length)}");
            for (var s = 0; s < path.Segments.Length; s++)
            {
                var segment = path.Segments[s];
                lines.Add(
                    $"  Segment[{Number(s)}] Attribute={Quote(segment.Attribute)} IsParent={segment.IsParent} Span={Span(segment.Span)} " +
                    $"NodeId={IndexOf(segment, segment.NodeId)} Name={IndexOf(segment, segment.Name)} Position={IndexOf(segment, segment.Position)}");
                for (var p = 0; p < segment.Predicates.Length; p++)
                {
                    lines.Add($"    Predicates[{Number(p)}] {Predicate(segment.Predicates[p])}");
                }
            }
        }

        if (!result.Issues.IsDefault)
        {
            foreach (var issue in result.Issues)
            {
                lines.Add($"Issue Kind={issue.Kind} Span={Span(issue.Span)} Message={Quote(issue.Message)}");
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>The dump itself, or its <see cref="Fingerprint"/> when it has more than <see cref="MaxInlineLines"/> lines.</summary>
    public static string Compact(string canonical) =>
        LineCount(canonical) <= MaxInlineLines ? canonical : Fingerprint(canonical);

    /// <summary><c>Sha256=... Lines=n</c> of a dump.</summary>
    public static string Fingerprint(string canonical) =>
        $"Sha256={HexDigest(canonical)} Lines={Number(LineCount(canonical))}";

    /// <summary>One digest over many dumps, in order, each terminated by a NUL, and their count.</summary>
    public static string CorpusDigest(IEnumerable<string> canonicals)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var count = 0;
        foreach (var canonical in canonicals)
        {
            hash.AppendData(Encoding.ASCII.GetBytes(canonical + "\0"));
            count++;
        }

        return $"Sha256={Convert.ToHexString(hash.GetHashAndReset())} Count={Number(count)}";
    }

    /// <summary>
    /// ASCII-only rendering of <paramref name="text"/> in double quotes: printable ASCII verbatim, <c>"</c> and
    /// <c>\</c> escaped, every other UTF-16 code unit (lone surrogates included) as <c>\uXXXX</c>.
    /// </summary>
    public static string Quote(string? text)
    {
        if (text is null)
        {
            return "null";
        }

        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            if (c is '"' or '\\')
            {
                builder.Append('\\').Append(c);
            }
            else if (c is >= ' ' and <= '~')
            {
                builder.Append(c);
            }
            else
            {
                builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
            }
        }

        return builder.Append('"').ToString();
    }

    private static string Predicate(ArchetypePathPredicate predicate) => predicate switch
    {
        NodeIdPredicate nodeId => $"NodeIdPredicate Value={Quote(nodeId.Value)} Span={Span(nodeId.Span)}",
        NameValuePredicate name => $"NameValuePredicate Value={Quote(name.Value)} Span={Span(name.Span)}",
        PositionPredicate position => $"PositionPredicate Value={Number(position.Value)} Span={Span(position.Span)}",
        _ => $"{predicate.GetType().FullName} Span={Span(predicate.Span)}",
    };

    // The typed accessor as the index of the identical predicate instance: '-' when absent, '!' when it is none of them.
    private static string IndexOf(ArchetypePathSegment segment, ArchetypePathPredicate? predicate)
    {
        if (predicate is null)
        {
            return "-";
        }

        for (var i = 0; i < segment.Predicates.Length; i++)
        {
            if (ReferenceEquals(segment.Predicates[i], predicate))
            {
                return Number(i);
            }
        }

        return "!";
    }

    private static string Span(ArchetypePathSpan span) => $"{Number(span.Start)}+{Number(span.Length)}";

    private static int LineCount(string canonical) => canonical.Count(c => c == '\n') + 1;

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // Hashes the ASCII rendering, because UTF-8 cannot encode a lone surrogate faithfully.
    private static string Digest(string text) => HexDigest(Quote(text));

    private static string HexDigest(string ascii) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(ascii)));
}
