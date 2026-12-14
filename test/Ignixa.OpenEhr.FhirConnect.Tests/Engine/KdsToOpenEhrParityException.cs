// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A difference from a KDS toOpenEHR golden that the parity test tolerates, pinned to its patient, its exact JSON Pointer,
/// its family and both values. There are no wildcards: one entry tolerates one difference.
/// </summary>
/// <param name="Patient">The MII example patient number (the fixture file name carries it).</param>
/// <param name="Pointer">The JSON Pointer of the difference, in the canonical RM JSON of the composition.</param>
/// <param name="Family">The named, parent-approved family (<c>N1</c> to <c>N4</c>) of DECISIONS p11 D5.</param>
/// <param name="Expected">The golden's value as JSON text; the text's member order and spacing are not significant.</param>
/// <param name="Actual">The output's value as JSON text, compared like <paramref name="Expected"/>; null when it is missing (absence is not JSON <c>null</c>).</param>
/// <param name="Reason">Why it is tolerated, citing the decision.</param>
internal sealed record KdsToOpenEhrParityException(int Patient, string Pointer, string Family, string Expected, string? Actual, string Reason)
{
    /// <summary>
    /// True when <paramref name="difference"/> is this exception: the same patient and exact pointer, with present values
    /// equal as <see cref="SemanticJson"/> compares them (exact numbers, member order ignored) and absence equal only to absence.
    /// </summary>
    public bool Matches(int patient, JsonDifference difference) =>
        Patient == patient && difference.Pointer == Pointer && SameValue(Expected, difference.Expected) && SameValue(Actual, difference.Actual);

    private static bool SameValue(string? pinned, string? reported) =>
        pinned is null || reported is null
            ? pinned is null && reported is null
            : SemanticJson.Compare(JsonNode.Parse(pinned), JsonNode.Parse(reported)).Count == 0;
}
