// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>One element step of a FHIR path with the calls after it; <paramref name="Element"/> is null for calls on the anchor itself.</summary>
internal sealed record FhirPathChunk(string? Element, string Text)
{
    // The writer parses as/ofType, the optional FHIR namespace and escaped discriminator literals.
    // Use those parsed steps for equality, but always give the writer the original text for diagnostics.
    public string CacheKey(FhirElement? definition)
    {
        if (Text == Element || !FhirPathParser.TryParse(Text, out var steps, out _))
        {
            return Text;
        }

        IEnumerable<PathStep> canonical = steps;
        // A single, valid assertion of a non-choice element's fixed type doesn't select another occurrence.
        // Never elide invalid or repeated casts: a cache hit must not bypass a writer refusal.
        if (definition is { IsChoice: false, Types.Count: 1 }
            && steps.Where(step => step.Kind == PathStepKind.Type).ToArray() is [var cast]
            && R4Schema.MatchType(definition.Types, cast.Name) is not null)
        {
            canonical = steps.Where(step => step.Kind != PathStepKind.Type);
        }

        return string.Join(".", canonical.Select(step => step.Kind switch
        {
            PathStepKind.Element => step.Name,
            PathStepKind.Type => $"as({step.Name})",
            _ => $"where({string.Join(".", step.WherePath)}='{step.Literal!.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}')",
        }));
    }
}
