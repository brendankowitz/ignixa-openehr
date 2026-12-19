// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// One segment of an emitted field's sub-path below its value slot, as a key spells it: <c>_normal_range</c>,
/// <c>_mapping:0</c>, an interval's <c>lower</c> (also the id of a bound template node).
/// </summary>
/// <param name="Name">The segment name without its <c>_</c> marker.</param>
/// <param name="IsRmAttribute">True for an <c>_</c> segment.</param>
/// <param name="Index">The list position of a repeated segment.</param>
internal readonly record struct SdtValueStep(string Name, bool IsRmAttribute, int? Index = null)
{
    public override string ToString() =>
        (IsRmAttribute ? "_" : string.Empty) + Name + (Index is { } index ? ":" + index.ToString(CultureInfo.InvariantCulture) : string.Empty);
}
