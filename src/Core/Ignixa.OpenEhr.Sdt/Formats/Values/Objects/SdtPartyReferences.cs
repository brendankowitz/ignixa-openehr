// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// A party's external reference (design section 4, Party reference): <c>|id</c>, <c>|id_namespace</c> (required with
/// an id) and <c>|id_scheme</c>. A scheme, explicit or from <c>ctx/id_scheme</c>, makes a <c>GENERIC_ID</c>; without one
/// the id is a <c>HIER_OBJECT_ID</c>, never one with a made-up scheme. The fields carry no reference type, so
/// <c>PARTY_REF.type</c> follows the party's role (<c>ORGANISATION</c> for a health care facility, <c>PERSON</c> for a
/// composer, performer, provider or subject, else <c>PARTY</c>) with an <c>assumed-reference</c> warning; a reference of
/// another type, id class or without a namespace cannot be written as fields.
/// </summary>
internal static class SdtPartyReferences
{
    public const string Id = "|id";
    public const string Namespace = "|id_namespace";
    public const string Scheme = "|id_scheme";

    private static readonly FrozenSet<string> Members = FrozenSet.Create(StringComparer.Ordinal, "namespace", "type", "id");
    private static readonly FrozenSet<string> IdMembers = FrozenSet.Create(StringComparer.Ordinal, "value");
    private static readonly FrozenSet<string> GenericIdMembers = FrozenSet.Create(StringComparer.Ordinal, "value", "scheme");

    /// <summary>Gets the own keys of a reference.</summary>
    public static ImmutableArray<string> Own { get; } = [Id, Namespace, Scheme];

    /// <summary>Returns the reference type the role of attribute <paramref name="role"/> implies.</summary>
    public static string TypeOf(string? role) => role switch
    {
        "health_care_facility" => "ORGANISATION",
        "composer" or "performer" or "provider" or "subject" => "PERSON",
        _ => "PARTY",
    };

    /// <summary>
    /// Reads the reference parts of <paramref name="input"/>, or returns <see langword="null"/> when there is no id; a
    /// namespace or scheme without an id, or an id without a namespace (explicit or from context), is <c>missing-required</c>.
    /// The inferred type is reported at <paramref name="path"/>.
    /// </summary>
    public static PartyRef? Read(SdtValueInput input, string? role, string path, SdtValueScope scope)
    {
        if (SdtScalars.String(input, Id, scope) is not { } id)
        {
            return input.Field(Namespace) is null && input.Field(Scheme) is null ? null : throw input.Missing();
        }

        string space = SdtScalars.String(input, Namespace, scope) ?? scope.References.TakeNamespace() ?? throw input.Missing();
        string? scheme = SdtScalars.String(input, Scheme, scope) ?? scope.References.TakeScheme();
        return Create(id, space, scheme, role, path, input.Field(Id)!.Ordinal, scope)!;
    }

    /// <summary>
    /// Returns the reference of <paramref name="id"/> in <paramref name="space"/>, a generic id when a scheme is given and a
    /// hierarchical one otherwise, its type implied by <paramref name="role"/> and reported at <paramref name="path"/>;
    /// <see langword="null"/> without a namespace, which a reference requires.
    /// </summary>
    public static PartyRef? Create(string id, string? space, string? scheme, string? role, string path, int ordinal, SdtValueScope scope)
    {
        if (space is null)
        {
            return null;
        }

        scope.Warn(SdtIssueCodes.AssumedReference, SdtIssueCodes.AssumedReferenceMessage, path, ordinal);
        return new PartyRef
        {
            Namespace = space,
            Type = TypeOf(role),
            Id = scheme is null ? new HierObjectId { Value = id } : new GenericId { Value = id, Scheme = scheme },
        };
    }

    /// <summary>
    /// Writes <paramref name="reference"/> (nothing for <see langword="null"/>); false, writing nothing, when reading the
    /// fields back would not restore it: another type than the role's, another id class, a missing namespace or value.
    /// </summary>
    public static bool Write(PartyRef? reference, string? role, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (reference is null)
        {
            return true;
        }

        if (reference.GetType() != typeof(PartyRef)
            || !writer.OnlyHandled(reference, Members)
            || reference is not { Namespace: { } space, Id.Value: { } id }
            || reference.Type != TypeOf(role)
            || !TryScheme(reference.Id, writer, out string? scheme))
        {
            return false;
        }

        writer.String(at, "id", id);
        writer.String(at, "id_namespace", space);
        writer.String(at, "id_scheme", scheme);
        return true;
    }

    /// <summary>Gets the scheme of a generic id, or none for a hierarchical id; false for an id the fields cannot carry.</summary>
    private static bool TryScheme(ObjectId id, SdtValueWriter writer, out string? scheme)
    {
        scheme = (id as GenericId)?.Scheme;
        return id.GetType() == typeof(GenericId)
            ? scheme is not null && writer.OnlyHandled(id, GenericIdMembers)
            : id.GetType() == typeof(HierObjectId) && writer.OnlyHandled(id, IdMembers);
    }
}
