// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// Where in its <see cref="SdtStagedObject"/> a field assigns: the object's own value, or a registered RM attribute of
/// it, then a descriptor-owned sub-path and the suffixes. Two fields with the same <see cref="Key"/> assign the same
/// slot. A <c>|raw</c> field replaces everything at its <see cref="Prefix"/>.
/// </summary>
internal sealed class SdtFieldAddress
{
    /// <param name="attribute">The registered RM attribute, or <see langword="null"/> for the object's own value.</param>
    /// <param name="attributeIndex">The attribute's list index, for a container attribute.</param>
    /// <param name="tail">The descriptor-owned sub-path below the object or attribute.</param>
    /// <param name="suffixes">The suffixes, after normalization; never <c>|raw</c>.</param>
    /// <param name="isRaw">True for a canonical fragment.</param>
    public SdtFieldAddress(string? attribute, int? attributeIndex, ImmutableArray<SdtFieldStep> tail, ImmutableArray<FlatSuffix> suffixes, bool isRaw)
    {
        Attribute = attribute;
        AttributeIndex = attributeIndex;
        Tail = tail;
        Suffixes = suffixes;
        IsRaw = isRaw;
        var builder = new StringBuilder();
        if (attribute is not null)
        {
            builder.Append(attribute);
            if (attributeIndex is { } index)
            {
                builder.Append(':').Append(index.ToString(CultureInfo.InvariantCulture));
            }
        }

        foreach (SdtFieldStep step in tail)
        {
            builder.Append('/').Append(step);
        }

        Prefix = builder.ToString();
        if (isRaw)
        {
            builder.Append("|raw");
        }

        foreach (FlatSuffix suffix in suffixes)
        {
            builder.Append('|').Append(suffix);
        }

        Key = builder.ToString();
    }

    /// <summary>Gets the registered RM attribute, or <see langword="null"/> for the object's own value.</summary>
    public string? Attribute { get; }

    /// <summary>Gets the attribute's list index, for a container attribute.</summary>
    public int? AttributeIndex { get; }

    /// <summary>Gets the descriptor-owned sub-path below the object or attribute.</summary>
    public ImmutableArray<SdtFieldStep> Tail { get; }

    /// <summary>Gets the suffixes, after normalization (a STRUCTURED <c>|value</c> carrier of a bare value is removed).</summary>
    public ImmutableArray<FlatSuffix> Suffixes { get; }

    /// <summary>Gets a value indicating whether the field is a canonical fragment.</summary>
    public bool IsRaw { get; }

    /// <summary>Gets the attribute and sub-path, without suffixes: <c>""</c> for the object's own value.</summary>
    public string Prefix { get; }

    /// <summary>Gets the slot, such as <c>links:0|type</c> or <c>|magnitude</c>; equal keys are the same slot.</summary>
    public string Key { get; }

    /// <summary>True when this address lies at or below <paramref name="prefix"/>.</summary>
    public bool IsWithin(string prefix) =>
        prefix.Length == 0
        || (Prefix.StartsWith(prefix, StringComparison.Ordinal) && (Prefix.Length == prefix.Length || Prefix[prefix.Length] == '/'));

    public override string ToString() => Key;
}
