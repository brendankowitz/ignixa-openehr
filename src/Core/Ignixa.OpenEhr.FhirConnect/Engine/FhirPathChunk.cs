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
    public string CacheKey => Text == Element || !FhirPathParser.TryParse(Text, out var steps, out _)
        ? Text
        : string.Join(".", steps.Select(step => step.Kind switch
        {
            PathStepKind.Element => step.Name,
            PathStepKind.Type => $"as({step.Name})",
            _ => $"where({string.Join(".", step.WherePath)}='{step.Literal!.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}')",
        }));
}
