// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// Which spellings of a value are the same slot, normalized before duplicates are checked (design sections 2 and 4).
/// <c>|value</c> of a text or parsable value is its bare value in either shape. In STRUCTURED, <c>|value</c> is also the
/// scalar carrier of a bare value that sits beside metadata, for value types whose descriptor has a bare form and no
/// <c>|value</c> of its own; a coded text's or ordinal's <c>|value</c> keeps its own meaning, and FLAT never uses the carrier.
/// </summary>
internal static class SdtValueCarriers
{
    /// <summary>The suffix that may carry a bare value.</summary>
    public const string ValueSuffix = "value";

    private static readonly FrozenSet<string> TextLike = FrozenSet.Create(StringComparer.Ordinal, "DV_TEXT", "DV_PARSABLE");

    private static readonly FrozenSet<string> Bare = FrozenSet.Create(
        StringComparer.Ordinal,
        "STRING",
        "DV_BOOLEAN",
        "DV_URI",
        "DV_EHR_URI",
        "DV_COUNT",
        "DV_DATE",
        "DV_TIME",
        "DV_DATE_TIME",
        "DV_DURATION",
        "DV_PROPORTION",
        "DV_MULTIMEDIA",
        "DV_IDENTIFIER");

    /// <summary>True when a sole <c>|value</c> on a value of <paramref name="rmType"/> read from <paramref name="shape"/> is its bare value.</summary>
    public static bool IsBareValue(string rmType, SdtShape shape) =>
        TextLike.Contains(rmType) || (shape == SdtShape.Structured && Bare.Contains(rmType));
}
