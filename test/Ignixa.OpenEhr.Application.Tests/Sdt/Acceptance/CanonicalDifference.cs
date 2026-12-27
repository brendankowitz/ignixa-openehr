// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// One difference between our canonical readback of a composition and EHRbase's: the aligned path, the change and both
/// values (<see langword="null"/> when absent). <see cref="Path"/> holds attribute names and ordinals only, never a value.
/// </summary>
public sealed record CanonicalDifference(ImmutableArray<CanonicalStep> Steps, CanonicalChange Change, JsonNode? Ours, JsonNode? Oracle)
{
    public string Path => "/" + string.Join('/', Steps);

    /// <summary>Gets the RM type of the object that owns the differing member.</summary>
    public string OwnerType => Steps[^1].OwnerType;

    public override string ToString() => $"'{Path}' ({OwnerType}) {Change}";
}
