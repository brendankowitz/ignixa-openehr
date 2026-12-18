// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// One segment of a field below the part of the key that binding resolves: an RM sub-path that the value descriptors
/// own (<c>_normal_range/lower</c>, <c>_participation:0/relationship</c>, <c>_mapping:0/target</c>). Binding checks it
/// against the closed table of <see cref="SdtValueTails"/> and keeps it as spelled; the descriptors check its suffixes and value.
/// </summary>
/// <param name="Name">The name as supplied, without its <c>_</c> marker.</param>
/// <param name="IsRmAttribute">True for an <c>_</c> segment.</param>
/// <param name="Index">The index, explicit or from an array position.</param>
/// <param name="IsIndexImplied">True when <paramref name="Index"/> came from a STRUCTURED array position, not <c>:i</c>.</param>
/// <param name="Span">The segment in the decoded property name it came from.</param>
/// <param name="IndexSpan">The <c>:i</c> index in that name, or an empty span at the segment's end when there is none.</param>
/// <param name="Ordinal">The property visit it came from.</param>
internal sealed record SdtFieldStep(string Name, bool IsRmAttribute, int? Index, bool IsIndexImplied, SdtSpan Span, SdtSpan IndexSpan, int Ordinal)
{
    /// <summary>Returns the step as a key would spell it, with an implied index written like an explicit one.</summary>
    public override string ToString() =>
        (IsRmAttribute ? "_" : string.Empty) + Name + (Index is { } index ? ":" + index.ToString(CultureInfo.InvariantCulture) : string.Empty);
}
