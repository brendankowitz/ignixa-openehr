// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// One <c>ctx/</c> field (Simplified Formats 4.3): an accepted context family, recorded for context resolution after
/// every field has bound. The value is the borrowed, undecoded JSON primitive.
/// </summary>
/// <param name="Name">The context family, such as <c>language</c> or <c>participation_name</c>.</param>
/// <param name="Index">The index of an indexed family, explicit or from an array position.</param>
/// <param name="Suffixes">The suffixes, as spelled.</param>
/// <param name="Value">The borrowed value; valid only during the call.</param>
/// <param name="Ordinal">The property visit that supplied the value.</param>
internal sealed record SdtStagedContextField(string Name, int? Index, ImmutableArray<FlatSuffix> Suffixes, JsonElement Value, int Ordinal)
{
    /// <summary>Gets the slot, such as <c>participation_name:0</c> or <c>health_care_facility|id</c>; equal keys are the same slot.</summary>
    public string Key { get; } = Name
        + (Index is { } index ? ":" + index.ToString(CultureInfo.InvariantCulture) : string.Empty)
        + string.Concat(Suffixes.Select(suffix => "|" + suffix));

    public override string ToString() => Key;
}
