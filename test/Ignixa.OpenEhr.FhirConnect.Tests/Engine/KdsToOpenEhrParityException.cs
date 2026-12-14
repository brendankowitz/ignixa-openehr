// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A difference from a KDS toOpenEHR golden that the parity test tolerates, pinned to its patient, its exact JSON Pointer,
/// its family and both values. There are no wildcards: one entry tolerates one difference.
/// </summary>
/// <param name="Patient">The MII example patient number (the fixture file name carries it).</param>
/// <param name="Pointer">The JSON Pointer of the difference, in the canonical RM JSON of the composition.</param>
/// <param name="Family">The named, parent-approved family (<c>N1</c> to <c>N4</c>) of DECISIONS p11 D5.</param>
/// <param name="Expected">The golden's value as compact JSON.</param>
/// <param name="Actual">The output's value as compact JSON; null when it is missing.</param>
/// <param name="Reason">Why it is tolerated, citing the decision.</param>
internal sealed record KdsToOpenEhrParityException(int Patient, string Pointer, string Family, string Expected, string? Actual, string Reason)
{
    public bool Matches(int patient, JsonDifference difference) =>
        Patient == patient && difference.Pointer == Pointer && difference.Expected == Expected && difference.Actual == Actual;
}
