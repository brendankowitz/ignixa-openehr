// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>A parsed openEHR path of a mapping or condition: its anchor and the relative archetype path below it (null for the anchor itself).</summary>
internal sealed record OpenEhrPathSpec(OpenEhrAnchor Anchor, ArchetypePath? Relative)
{
    /// <summary>The spec of an absent path: the preceding occurrence.</summary>
    public static readonly OpenEhrPathSpec PrecedingOccurrence = new(OpenEhrAnchor.OpenEhrRoot, null);

    /// <summary>
    /// Parses <c>$composition</c>, <c>$archetype</c>, <c>$openehrRoot</c> (any letter case, as in <c>$openEHRRoot</c>) and
    /// <c>$reference</c>, each optionally followed by <c>/</c> and a relative archetype path, or a relative archetype path.
    /// A leading <c>/</c> on a path without a variable (<c>/data[at0003]/items</c>) also means the preceding occurrence,
    /// not the composition root: FHIR Connect paths are relative to the occurrence they are evaluated at, and
    /// <c>$composition</c> names the root explicitly.
    /// </summary>
    /// <returns>Null when the text does not parse; <paramref name="error"/> then says why, by position.</returns>
    public static OpenEhrPathSpec? Parse(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(text))
        {
            return PrecedingOccurrence;
        }

        var anchor = OpenEhrAnchor.OpenEhrRoot;
        var rest = text;
        if (text[0] == '$')
        {
            var end = text.IndexOf('/', StringComparison.Ordinal);
            var name = end < 0 ? text : text[..end];
            rest = end < 0 ? string.Empty : text[end..];
            OpenEhrAnchor? known = name.ToUpperInvariant() switch
            {
                "$COMPOSITION" => OpenEhrAnchor.Composition,
                "$ARCHETYPE" => OpenEhrAnchor.Archetype,
                "$OPENEHRROOT" => OpenEhrAnchor.OpenEhrRoot,
                "$REFERENCE" => OpenEhrAnchor.Reference,
                _ => null,
            };
            if (known is null)
            {
                error = $"the variable at the start of the path is not one of $composition, $archetype, $openehrRoot or $reference";
                return null;
            }

            anchor = known.Value;
            if (anchor == OpenEhrAnchor.Reference && rest.Length > 0)
            {
                error = "$reference cannot be followed by a path";
                return null;
            }
        }

        if (rest.StartsWith('/', StringComparison.Ordinal))
        {
            rest = rest[1..];
        }

        if (rest.Length == 0)
        {
            return new OpenEhrPathSpec(anchor, null);
        }

        var parsed = ArchetypePath.Parse(rest);
        if (!parsed.IsSuccess || parsed.Path.IsAbsolute)
        {
            var offset = text.Length - rest.Length;
            error = parsed.IsSuccess
                ? $"unexpected '/' at position {offset}"
                : string.Join("; ", parsed.Issues.Select(issue => $"position {issue.Span.Start + offset}: {issue.Kind}"));
            return null;
        }

        return new OpenEhrPathSpec(anchor, parsed.Path);
    }
}
