// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// <c>PARTY_PROXY</c> and its concrete types (design section 4; Simplified Formats 5.20-5.23). The concrete type is
/// <c>PARTY_SELF</c> for an explicit <c>|_type</c> of that name or a slot context declares self
/// (<c>ctx/composer_self</c>); otherwise <c>PARTY_RELATED</c> when <c>/_relationship</c> is supplied and
/// <c>PARTY_IDENTIFIED</c> for identity fields. A missing name never makes a self party. A self party carries only its
/// reference; an identified party <c>|name</c>, the reference and <c>/_identifier:i</c>, and needs one of them; a related
/// party also its required <c>/_relationship</c>, which no other type takes. Every type must conform to the slot.
/// </summary>
internal static class SdtPartyCodec
{
    public const string SelfType = "PARTY_SELF";
    public const string IdentifiedType = "PARTY_IDENTIFIED";
    public const string RelatedType = "PARTY_RELATED";

    private const string TypeKey = "|_type";
    private const string Name = "|name";
    private const string IdentifierStep = "_identifier";
    private const string RelationshipStep = "_relationship";

    private static readonly SdtValueShape SelfShape = new([TypeKey, .. SdtPartyReferences.Own], []);
    private static readonly SdtValueShape IdentifiedShape = SelfShape.With([Name], [IdentifierStep]);
    private static readonly SdtValueShape RelatedShape = IdentifiedShape.With([], [RelationshipStep]);

    private static readonly FrozenSet<string> SelfMembers = FrozenSet.Create(StringComparer.Ordinal, "external_ref");
    private static readonly FrozenSet<string> IdentifiedMembers = FrozenSet.Create(StringComparer.Ordinal, "external_ref", "name", "identifiers");
    private static readonly FrozenSet<string> RelatedMembers = IdentifiedMembers.Append("relationship").ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Gets the slot of one identifier of an identified party.</summary>
    public static SdtValueSlot IdentifierSlot { get; } = SdtValueSlot.Of(RmTypeRegistry.Get(IdentifiedType).FindAttribute("identifiers")!, "DV_IDENTIFIER")!;

    /// <summary>Gets the slot of a related party's relationship.</summary>
    public static SdtValueSlot RelationshipSlot { get; } = SdtValueSlot.Of(RmTypeRegistry.Get(RelatedType).FindAttribute("relationship")!, "DV_CODED_TEXT")!;

    public static object Read(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(RelatedShape);
        string type = ConcreteType(input, slot, scope);
        if (type == SelfType)
        {
            if (slot.IsPartySelf && input.Field(Name) is { } name)
            {
                throw input.Conflict(name.Ordinal);
            }

            input.Expect(SelfShape);
            return new PartySelf { ExternalRef = SdtPartyReferences.Read(input, slot.AttributeName, input.Path, scope) };
        }

        input.Expect(type == RelatedType ? RelatedShape : IdentifiedShape);
        PartyIdentified party = type == RelatedType ? new PartyRelated() : new PartyIdentified();
        party.Name = SdtScalars.String(input, Name, scope);
        party.ExternalRef = SdtPartyReferences.Read(input, slot.AttributeName, input.Path, scope);
        IReadOnlyList<SdtValueInput> identifiers = input.Children(IdentifierStep, "identifiers", scope.Ledger);
        if (identifiers.Count > 0)
        {
            party.Identifiers = [.. identifiers.Select(identifier => (DvIdentifier)SdtValueCodec.Read(identifier, IdentifierSlot, scope))];
        }

        if (party.Name is null && party.ExternalRef is null && identifiers.Count == 0)
        {
            throw input.Missing();
        }

        if (party is PartyRelated related)
        {
            related.Relationship = input.Child(RelationshipStep, "relationship") is { } relationship
                ? (DvCodedText)SdtValueCodec.Read(relationship, RelationshipSlot, scope)
                : throw input.Missing();
        }

        return party;
    }

    /// <summary>
    /// Writes a self, identified or related party of the slot's type; <c>|_type</c> only for a self party whose slot context
    /// does not declare self. A party the fields cannot carry (no identity, a related party in a slot whose fields take no
    /// relationship, a reference the role does not imply, another subtype) needs a fragment.
    /// </summary>
    public static bool Write(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() == typeof(PartySelf))
        {
            if (!writer.OnlyHandled(value, SelfMembers))
            {
                return false;
            }

            if (!slot.IsPartySelf)
            {
                writer.String(at, "_type", SelfType);
            }

            return SdtPartyReferences.Write(((PartySelf)value).ExternalRef, slot.AttributeName, writer, at);
        }

        bool related = value.GetType() == typeof(PartyRelated);
        if (slot.IsPartySelf
            || !(related || value.GetType() == typeof(PartyIdentified))
            || (related && slot.LogicalType == IdentifiedType)
            || !writer.OnlyHandled(value, related ? RelatedMembers : IdentifiedMembers))
        {
            return false;
        }

        var party = (PartyIdentified)value;
        if (party is { Name: null, ExternalRef: null, Identifiers: null or [] } || (party is PartyRelated { Relationship: null }))
        {
            return false;
        }

        writer.String(at, "name", party.Name);
        if (!SdtPartyReferences.Write(party.ExternalRef, slot.AttributeName, writer, at) || !WriteIdentifiers(party.Identifiers, writer, at))
        {
            return false;
        }

        if (party is PartyRelated { Relationship: { } relationship })
        {
            writer.Value(at.Then("relationship", true), relationship, RelationshipSlot);
        }

        return true;
    }

    /// <summary>Writes identifiers at <c>/_identifier:i</c>; false for a missing item, which no field can carry.</summary>
    private static bool WriteIdentifiers(List<DvIdentifier>? identifiers, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        for (int index = 0; index < (identifiers?.Count ?? 0); index++)
        {
            if (identifiers![index] is not { } identifier)
            {
                return false;
            }

            writer.Value(at.Then("identifier", true, index), identifier, IdentifierSlot);
        }

        return true;
    }

    /// <summary>
    /// The concrete type: self when context declares it (a different <c>|_type</c> conflicts), else an explicit
    /// <c>|_type</c> (one of the three party types conforming to the slot, else <c>wrong-type</c>), else related or
    /// identified by whether a relationship is supplied.
    /// </summary>
    private static string ConcreteType(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        string? spelled = SdtScalars.String(input, TypeKey, scope);
        if (slot.IsPartySelf)
        {
            return spelled is null or SelfType ? SelfType : throw input.Conflict(input.Field(TypeKey)!.Ordinal);
        }

        string type = spelled ?? (input.Child(RelationshipStep, "relationship") is not null ? RelatedType : IdentifiedType);
        return type is SelfType or IdentifiedType or RelatedType && RmTypeRegistry.Get(type).Conforms(slot.LogicalType)
            ? type
            : throw input.WrongType(input.Field(TypeKey)?.Ordinal ?? input.Ordinal);
    }
}
