// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The descriptors of the bare scalars and the identifier (design section 4): <c>STRING</c>, <c>DV_BOOLEAN</c>,
/// <c>DV_URI</c> and <c>DV_EHR_URI</c> are their bare value; <c>DV_IDENTIFIER</c> is <c>|id</c> (or a bare id on input,
/// required), <c>|type</c>, <c>|issuer</c> and <c>|assigner</c>.
/// </summary>
internal static class SdtSimpleCodec
{
    /// <summary>The descriptor of a primitive string slot.</summary>
    public const string StringType = "STRING";

    private const string Id = "|id";
    private const string EhrUriType = "DV_EHR_URI";

    private static readonly SdtValueShape BareOnly = new([SdtValueShape.Bare], []);
    private static readonly SdtValueShape IdentifierShape = new([SdtValueShape.Bare, Id, "|type", "|issuer", "|assigner"], []);
    private static readonly FrozenSet<string> ValueMembers = FrozenSet.Create(StringComparer.Ordinal, "value");
    private static readonly FrozenSet<string> IdentifierMembers = FrozenSet.Create(StringComparer.Ordinal, "issuer", "assigner", "id", "type");

    public static object ReadString(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(BareOnly);
        return SdtScalars.String(input, SdtValueShape.Bare, scope) ?? throw input.Missing();
    }

    public static object ReadBoolean(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(BareOnly);
        return new DvBoolean { Value = SdtScalars.Boolean(input, SdtValueShape.Bare, scope) ?? throw input.Missing() };
    }

    /// <summary>Reads a URI as the slot's concrete type; the text is kept as written, its syntax is left to RM validation.</summary>
    public static object ReadUri(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(BareOnly);
        string value = SdtScalars.String(input, SdtValueShape.Bare, scope) ?? throw input.Missing();
        return slot.Descriptor == EhrUriType ? new DvEhrUri { Value = value } : new DvUri { Value = value };
    }

    /// <summary>Reads an identifier; its required id comes from <c>|id</c> or the bare value, not both (<c>conflict</c>).</summary>
    public static object ReadIdentifier(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(IdentifierShape);
        if (input.Field(SdtValueShape.Bare) is { } bare && input.Field(Id) is { } id)
        {
            throw input.Conflict(Math.Max(bare.Ordinal, id.Ordinal));
        }

        return new DvIdentifier
        {
            Id = SdtScalars.String(input, Id, scope) ?? SdtScalars.String(input, SdtValueShape.Bare, scope) ?? throw input.Missing(),
            Type = SdtScalars.String(input, "|type", scope),
            Issuer = SdtScalars.String(input, "|issuer", scope),
            Assigner = SdtScalars.String(input, "|assigner", scope),
        };
    }

    public static bool WriteString(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value is not string text)
        {
            return false;
        }

        writer.String(at, null, text);
        return true;
    }

    public static bool WriteBoolean(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(DvBoolean) || !writer.OnlyHandled(value, ValueMembers))
        {
            return false;
        }

        writer.Boolean(at, null, ((DvBoolean)value).Value);
        return true;
    }

    /// <summary>Writes a URI of exactly the slot's type; an <c>DV_EHR_URI</c> in a <c>DV_URI</c> slot needs a fragment to keep its type.</summary>
    public static bool WriteUri(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        Type expected = slot.Descriptor == EhrUriType ? typeof(DvEhrUri) : typeof(DvUri);
        if (value.GetType() != expected || !writer.OnlyHandled(value, ValueMembers))
        {
            return false;
        }

        writer.String(at, null, ((DvUri)value).Value);
        return true;
    }

    /// <summary>Writes an identifier; one without its id would be refused on reading, so it needs a fragment.</summary>
    public static bool WriteIdentifier(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value is not DvIdentifier { Id: not null } identifier || value.GetType() != typeof(DvIdentifier) || !writer.OnlyHandled(value, IdentifierMembers))
        {
            return false;
        }

        writer.String(at, "id", identifier.Id);
        writer.String(at, "type", identifier.Type);
        writer.String(at, "issuer", identifier.Issuer);
        writer.String(at, "assigner", identifier.Assigner);
        return true;
    }
}
