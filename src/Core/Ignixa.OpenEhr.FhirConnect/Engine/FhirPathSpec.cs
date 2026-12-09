// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// A FHIR path of a mapping split for resolution: its anchor (<c>$resource</c>, <c>$fhirRoot</c> or none) and its
/// steps grouped per element, each group being the element name with the <c>ofType</c>/<c>as</c>/<c>where</c> calls
/// after it. A leading call group without an element (<c>$fhirRoot.as(Reference)</c>) applies to the anchor itself.
/// The text of each group is passed to the writer, which validates it.
/// </summary>
internal sealed record FhirPathSpec(FhirAnchor Anchor, IReadOnlyList<FhirPathChunk> Chunks)
{
    private static readonly string[] Functions = ["ofType(", "as(", "where("];

    /// <summary>Splits <paramref name="text"/>; null with <paramref name="error"/> for an unknown variable or an empty segment, before any step is resolved.</summary>
    public static FhirPathSpec? Parse(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(text))
        {
            return new FhirPathSpec(FhirAnchor.FhirRoot, []);
        }

        var tokens = SplitTopLevel(text);
        if (tokens.Exists(token => token.Length == 0))
        {
            error = "the path has an empty segment (a dot at its start or end, or two dots in a row)";
            return null;
        }

        var anchor = FhirAnchor.FhirRoot;
        if (tokens[0].StartsWith('$') || tokens[0].StartsWith('%'))
        {
            FhirAnchor? known = tokens[0].ToUpperInvariant() switch
            {
                "$RESOURCE" => FhirAnchor.Resource,
                "$FHIRROOT" => FhirAnchor.FhirRoot,
                _ => null,
            };
            if (known is null)
            {
                error = "the variable at the start of the path is not $resource or $fhirRoot";
                return null;
            }

            anchor = known.Value;
            tokens.RemoveAt(0);
        }

        List<FhirPathChunk> chunks = [];
        foreach (var token in tokens)
        {
            if (IsFunction(token) && chunks.Count > 0)
            {
                chunks[^1] = chunks[^1] with { Text = chunks[^1].Text + "." + token };
            }
            else
            {
                chunks.Add(new FhirPathChunk(IsFunction(token) ? null : token, token));
            }
        }

        return new FhirPathSpec(anchor, chunks);
    }

    private static bool IsFunction(string token) => Functions.Any(function => token.StartsWith(function, StringComparison.Ordinal));

    /// <summary>Splits at dots outside parentheses and quotes, so <c>where(code.coding='a.b')</c> stays one token.</summary>
    private static List<string> SplitTopLevel(string text)
    {
        List<string> tokens = [];
        var rest = text.AsSpan();
        while (true)
        {
            var length = SegmentLength(rest);
            tokens.Add(rest[..length].ToString());
            if (length == rest.Length)
            {
                return tokens;
            }

            rest = rest[(length + 1)..];
        }
    }

    // Lexing does not validate. Security intent can therefore use the same segment boundaries before a bad suffix is rejected.
    internal static int SegmentLength(ReadOnlySpan<char> text)
    {
        var depth = 0;
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '\\' when quoted:
                    index++;
                    break;
                case '\'':
                    quoted = !quoted;
                    break;
                case '(' when !quoted:
                    depth++;
                    break;
                case ')' when !quoted:
                    depth--;
                    break;
                case '.' when !quoted && depth == 0:
                    return index;
            }
        }

        return text.Length;
    }
}
