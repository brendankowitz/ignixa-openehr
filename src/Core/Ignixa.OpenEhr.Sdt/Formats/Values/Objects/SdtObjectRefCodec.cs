// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// <c>OBJECT_REF</c> (<c>_work_flow_id</c>, <c>_guideline_id</c>, <c>ctx/work_flow_id</c>; Simplified Formats 5.17):
/// <c>|id</c>, <c>|namespace</c>, <c>|type</c> and <c>|scheme</c> (also read as <c>|id_scheme</c>, as the examples spell
/// it), all required, into a <c>GENERIC_ID</c>. A missing namespace or scheme comes from <c>ctx/id_namespace</c> or
/// <c>ctx/id_scheme</c> when supplied, never from anything else. Another identifier class, a reference subtype or a
/// missing part needs a fragment.
/// </summary>
internal static class SdtObjectRefCodec
{
    private const string Id = "|id";
    private const string Namespace = "|namespace";
    private const string Type = "|type";
    private const string Scheme = "|scheme";
    private const string IdScheme = "|id_scheme";

    private static readonly SdtValueShape Shape = new([Id, Namespace, Type, Scheme, IdScheme], []);
    private static readonly FrozenSet<string> Members = FrozenSet.Create(StringComparer.Ordinal, "namespace", "type", "id");
    private static readonly FrozenSet<string> GenericIdMembers = FrozenSet.Create(StringComparer.Ordinal, "value", "scheme");

    public static object Read(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(Shape);
        if (input.Field(Scheme) is { } scheme && input.Field(IdScheme) is { } alias)
        {
            throw input.Conflict(Math.Max(scheme.Ordinal, alias.Ordinal));
        }

        string id = SdtScalars.String(input, Id, scope) ?? throw input.Missing();
        return new ObjectRef
        {
            Namespace = SdtScalars.String(input, Namespace, scope) ?? scope.References.TakeNamespace() ?? throw input.Missing(),
            Type = SdtScalars.String(input, Type, scope) ?? throw input.Missing(),
            Id = new GenericId
            {
                Value = id,
                Scheme = SdtScalars.String(input, Scheme, scope) ?? SdtScalars.String(input, IdScheme, scope) ?? scope.References.TakeScheme() ?? throw input.Missing(),
            },
        };
    }

    public static bool Write(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(ObjectRef) || !writer.OnlyHandled(value, Members))
        {
            return false;
        }

        var reference = (ObjectRef)value;
        if (reference is not { Namespace: { } space, Type: { } type, Id: GenericId { Value: { } id, Scheme: { } scheme } generic }
            || generic.GetType() != typeof(GenericId)
            || !writer.OnlyHandled(generic, GenericIdMembers))
        {
            return false;
        }

        writer.String(at, "id", id);
        writer.String(at, "namespace", space);
        writer.String(at, "type", type);
        writer.String(at, "scheme", scheme);
        return true;
    }
}
