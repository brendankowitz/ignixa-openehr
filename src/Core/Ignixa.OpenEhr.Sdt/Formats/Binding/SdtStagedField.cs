// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// One field assigned to a <see cref="SdtStagedObject"/>. The value is the borrowed, undecoded JSON token: a primitive,
/// or the canonical object of a <c>|raw</c> field; the value descriptors decode it.
/// </summary>
/// <param name="Address">Where in the object the field assigns.</param>
/// <param name="Value">The borrowed value; valid only during the call.</param>
/// <param name="Ordinal">The property visit that supplied the value.</param>
internal sealed record SdtStagedField(SdtFieldAddress Address, JsonElement Value, int Ordinal)
{
    public override string ToString() => Address.Key;
}
