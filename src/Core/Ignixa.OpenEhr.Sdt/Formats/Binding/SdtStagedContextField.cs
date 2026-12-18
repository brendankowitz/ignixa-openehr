// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// One <c>ctx/</c> field (Simplified Formats 4.3): an accepted context family, recorded for context resolution after
/// every field has bound. The value is the borrowed, undecoded JSON primitive.
/// </summary>
internal sealed class SdtStagedContextField
{
    private SdtStagedContextField(string name, int? index, ImmutableArray<FlatSuffix> suffixes, JsonElement value, int ordinal, string key)
    {
        Name = name;
        Index = index;
        Suffixes = suffixes;
        Value = value;
        Ordinal = ordinal;
        Key = key;
    }

    /// <summary>Gets the context family, such as <c>language</c> or <c>participation_name</c>.</summary>
    public string Name { get; }

    /// <summary>Gets the index of an indexed family, explicit or from an array position.</summary>
    public int? Index { get; }

    /// <summary>Gets the suffixes, as spelled.</summary>
    public ImmutableArray<FlatSuffix> Suffixes { get; }

    /// <summary>Gets the borrowed value; valid only during the call.</summary>
    public JsonElement Value { get; }

    /// <summary>Gets the property visit that supplied the value.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the slot, such as <c>participation_name:0</c> or <c>health_care_facility|id</c>; equal keys are the same slot.</summary>
    public string Key { get; }

    /// <summary>Returns the field, its <see cref="Key"/> charged to <paramref name="ledger"/> as text before it is built (<c>text-limit</c>).</summary>
    public static SdtStagedContextField Create(string name, int? index, ImmutableArray<FlatSuffix> suffixes, JsonElement value, int ordinal, SdtLedger ledger)
    {
        long length = name.Length + SdtFieldAddress.IndexLength(index);
        foreach (FlatSuffix suffix in suffixes)
        {
            length += 1 + suffix.Name.Length + SdtFieldAddress.IndexLength(suffix.Index);
        }

        ledger.ChargeText(length, ordinal);
        var key = new StringBuilder(name, (int)length);
        if (index is { } position)
        {
            key.Append(':').Append(position.ToString(CultureInfo.InvariantCulture));
        }

        foreach (FlatSuffix suffix in suffixes)
        {
            key.Append('|').Append(suffix);
        }

        return new SdtStagedContextField(name, index, suffixes, value, ordinal, key.ToString());
    }

    public override string ToString() => Key;
}