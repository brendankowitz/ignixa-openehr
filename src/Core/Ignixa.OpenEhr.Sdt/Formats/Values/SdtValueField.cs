// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// One field a value descriptor emits, relative to its value slot: the sub-path, the suffix (<see langword="null"/> for
/// the bare value, <c>raw</c> for a fragment) and the JSON value. A bare value records the RM type of the value it is the
/// bare form of (a sub-value's, at a sub-path), which decides whether STRUCTURED may carry it as <c>|value</c> beside
/// other parts.
/// </summary>
/// <param name="Path">The sub-path segments below the slot.</param>
/// <param name="Suffix">The suffix, or <see langword="null"/> for the bare value.</param>
/// <param name="Value">The JSON value.</param>
/// <param name="BareType">For a bare value, the RM type of the value it belongs to, when known.</param>
internal sealed record SdtValueField(ImmutableArray<SdtValueStep> Path, string? Suffix, SdtValueToken Value, string? BareType = null)
{
    /// <summary>Gets the field as a FLAT key relative to the slot: <c>/_normal_range/lower|magnitude</c>, <c>|unit</c>, <c>""</c> for the bare value.</summary>
    public string Key
    {
        get
        {
            var key = new StringBuilder();
            foreach (SdtValueStep step in Path)
            {
                key.Append('/').Append(step);
            }

            return Suffix is null ? key.ToString() : key.Append('|').Append(Suffix).ToString();
        }
    }

    public override string ToString() => Key;
}
