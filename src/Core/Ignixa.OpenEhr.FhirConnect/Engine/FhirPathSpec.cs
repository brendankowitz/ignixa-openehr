// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>One fully parsed target. Validation uses the steps; occurrence binding uses their original per-element text.</summary>
internal sealed record FhirPathSpec(FhirAnchor Anchor, IReadOnlyList<PathStep> Steps, IReadOnlyList<FhirPathChunk> Chunks)
{
    public static FhirPathSpec? Parse(string? text, out string? error)
    {
        error = null;
        var anchor = FhirAnchor.FhirRoot;
        if (text is null)
        {
            return new(anchor, [], []);
        }

        var start = 0;
        if (text.StartsWith('$', StringComparison.Ordinal))
        {
            var dot = text.IndexOf('.', StringComparison.Ordinal);
            var variable = text.AsSpan(0, dot < 0 ? text.Length : dot);
            if (Ascii.EqualsIgnoreCase(variable, "$resource"))
            {
                anchor = FhirAnchor.Resource;
            }
            else if (!Ascii.EqualsIgnoreCase(variable, "$fhirRoot"))
            {
                error = "the variable at the start of the path is not $resource or $fhirRoot";
                return null;
            }

            if (dot < 0)
            {
                return new(anchor, [], []);
            }

            start = dot + 1;
        }

        if (start == text.Length)
        {
            error = "the path has an empty segment";
            return null;
        }

        var chunks = PublishedFhirPathParser.ParseChunks(text, start, out var steps, out error);
        return chunks is null ? null : new(anchor, steps, chunks);
    }
}
