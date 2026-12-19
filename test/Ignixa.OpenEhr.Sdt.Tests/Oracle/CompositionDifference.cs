// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One difference between the composition we read from a captured wire document and EHRbase's canonical readback of the
/// same case: the aligned path (<see cref="Steps"/>), the change and both values (<see langword="null"/> when absent).
/// <see cref="Describe"/> names the case, format, safe RM path, owner type and change but never a value.
/// </summary>
internal sealed record CompositionDifference(
    CompositionComparison Comparison,
    ImmutableArray<CompositionStep> Steps,
    CompositionChange Change,
    JsonNode? Ours,
    JsonNode? Oracle)
{
    /// <summary>Gets the safe RM path: registered attribute names and zero-based ordinals only.</summary>
    public string Path => "/" + string.Join('/', Steps);

    /// <summary>Gets the RM type of the object that owns the differing member.</summary>
    public string OwnerType => Steps[^1].OwnerType;

    /// <summary>Gets the safe RM path of the object that owns the last <paramref name="members"/> steps.</summary>
    public string OwnerPath(int members) => "/" + string.Join('/', Steps.Take(Steps.Length - members));

    public string Describe() => $"{Comparison.Case} {Comparison.Format} '{Path}' ({OwnerType}) {Change}";

    public override string ToString() => Describe();
}
