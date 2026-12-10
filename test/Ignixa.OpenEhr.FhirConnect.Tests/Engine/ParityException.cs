// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>A difference from a KDS golden that the parity test tolerates, pinned to its file, pointer and both values.</summary>
/// <param name="File">The golden's file name (under kds/laborbericht/toFHIR/output).</param>
/// <param name="Pointer">The JSON Pointer of the difference.</param>
/// <param name="Expected">The golden's value as compact JSON; null when the output has an extra node.</param>
/// <param name="Actual">The output's value as compact JSON; null when it is missing.</param>
/// <param name="Reason">Why it is tolerated.</param>
internal sealed record ParityException(string File, string Pointer, string? Expected, string? Actual, string Reason)
{
    public bool Matches(string file, JsonDifference difference) =>
        File == file && difference.Pointer == Pointer && difference.Expected == Expected && difference.Actual == Actual;
}
