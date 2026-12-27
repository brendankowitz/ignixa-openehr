// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// <c>PARTICIPATION</c> (Simplified Formats 5.16): <c>|function</c> text (required), <c>|mode</c> the display of a
/// participation-mode term, and the performer inlined at the same level: <c>|name</c>, the reference parts,
/// <c>|identifiers_id:i</c> (required per identifier), <c>|identifiers_issuer:i</c>, <c>|identifiers_assigner:i</c> and
/// <c>|identifiers_type:i</c>, and <c>/relationship</c>, which makes it a related party. The performer needs an identity.
/// A mode is resolved only through the caller's terminology rows (<c>unresolved-term</c> otherwise) and written as its
/// display only when those rows restore the same term; a time, a coded function, a richer mode or another performer
/// type needs the whole participation as a fragment.
/// </summary>
internal static class SdtParticipationCodec
{
    /// <summary>The openEHR terminology group of participation modes.</summary>
    public const string ModeGroup = "participation mode";

    private const string Function = "|function";
    private const string Mode = "|mode";
    private const string Name = "|name";
    private const string RelationshipStep = "relationship";
    private const string IdentifierId = "identifiers_id";
    private const string IdentifierIssuer = "identifiers_issuer";
    private const string IdentifierAssigner = "identifiers_assigner";
    private const string IdentifierType = "identifiers_type";

    private static readonly FrozenSet<string> IdentifierSuffixes = FrozenSet.Create(StringComparer.Ordinal, IdentifierId, IdentifierIssuer, IdentifierAssigner, IdentifierType);

    private static readonly SdtValueShape Shape = new(
        [Function, Mode, Name, .. SdtPartyReferences.Own], [RelationshipStep], IdentifierSuffixes.Select(suffix => "|" + suffix));

    private static readonly FrozenSet<string> Members = FrozenSet.Create(StringComparer.Ordinal, "function", "mode", "performer");
    private static readonly FrozenSet<string> TextMembers = FrozenSet.Create(StringComparer.Ordinal, "value");
    private static readonly FrozenSet<string> CodedMembers = FrozenSet.Create(StringComparer.Ordinal, "value", "defining_code");
    private static readonly FrozenSet<string> PhraseMembers = FrozenSet.Create(StringComparer.Ordinal, "terminology_id", "code_string");
    private static readonly FrozenSet<string> IdentifiedMembers = FrozenSet.Create(StringComparer.Ordinal, "external_ref", "name", "identifiers");
    private static readonly FrozenSet<string> RelatedMembers = IdentifiedMembers.Append("relationship").ToFrozenSet(StringComparer.Ordinal);

    public static object Read(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(Shape);
        string function = SdtScalars.String(input, Function, scope) ?? throw input.Missing();
        DvCodedText? mode = SdtScalars.String(input, Mode, scope) is { } display
            ? ResolveMode(display, scope) ?? throw input.Unresolved()
            : null;
        return new Participation
        {
            Function = new DvText { Value = function },
            Mode = mode,
            Performer = ReadPerformer(input, scope),
        };
    }

    /// <summary>
    /// Returns the participation-mode term displayed as <paramref name="display"/> in the scope's language, from the
    /// caller's rows only; <see langword="null"/> when no single row has it. A row's code past the identifier limit is
    /// refused (<c>value-limit</c>).
    /// </summary>
    public static DvCodedText? ResolveMode(string display, SdtValueScope scope) =>
        scope.Language is { } language && scope.Terminology.ByDisplay(ModeGroup, language, display) is { } row
            ? ModeTerm(row.Code, row.Display)
            : null;

    private static DvCodedText ModeTerm(string code, string display)
    {
        SdtIdentifiers.CheckValue(code, ordinal: null);
        return new DvCodedText { Value = display, DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = SdtTerms.OpenEhr }, CodeString = code } };
    }

    public static bool Write(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(Participation) || !writer.OnlyHandled(value, Members))
        {
            return false;
        }

        var participation = (Participation)value;
        if (participation.Function is not { Value: { } function } text || text.GetType() != typeof(DvText) || !writer.OnlyHandled(text, TextMembers))
        {
            return false;
        }

        string? mode = null;
        if (participation.Mode is { } coded && (mode = ModeDisplay(coded, writer)) is null)
        {
            return false;
        }

        writer.String(at, "function", function);
        writer.String(at, "mode", mode);
        return WritePerformer(participation.Performer, writer, at);
    }

    private static PartyIdentified ReadPerformer(SdtValueInput input, SdtValueScope scope)
    {
        SdtValueInput? relationship = input.Child(RelationshipStep, "performer/relationship");
        PartyIdentified performer = relationship is null ? new PartyIdentified() : new PartyRelated();
        performer.Name = SdtScalars.String(input, Name, scope);
        performer.ExternalRef = SdtPartyReferences.Read(input, "performer", input.Path + "/performer", scope);
        int count = input.IndexedCount(IdentifierSuffixes, "performer/identifiers", scope.Ledger);
        if (count > 0)
        {
            scope.Ledger.ChargeWork(count);
            performer.Identifiers = [.. Enumerable.Range(0, count).Select(index => ReadIdentifier(input, index, scope))];
        }

        if (performer is { Name: null, ExternalRef: null, Identifiers: null })
        {
            throw input.Missing();
        }

        if (performer is PartyRelated related)
        {
            related.Relationship = (DvCodedText)SdtValueCodec.Read(relationship!, SdtPartyCodec.RelationshipSlot, scope);
        }

        return performer;
    }

    private static DvIdentifier ReadIdentifier(SdtValueInput input, int index, SdtValueScope scope)
    {
        string position = ":" + index.ToString(CultureInfo.InvariantCulture);
        return new DvIdentifier
        {
            Id = SdtScalars.String(input, "|" + IdentifierId + position, scope) ?? throw input.Missing(),
            Issuer = SdtScalars.String(input, "|" + IdentifierIssuer + position, scope),
            Assigner = SdtScalars.String(input, "|" + IdentifierAssigner + position, scope),
            Type = SdtScalars.String(input, "|" + IdentifierType + position, scope),
        };
    }

    /// <summary>
    /// Returns the display a mode is written as: only a plain openEHR term whose display the caller's rows resolve back to
    /// the same code; otherwise <see langword="null"/>.
    /// </summary>
    private static string? ModeDisplay(DvCodedText mode, SdtValueWriter writer) =>
        mode.GetType() == typeof(DvCodedText)
        && writer.OnlyHandled(mode, CodedMembers)
        && mode is { Value: { } display, DefiningCode: { TerminologyId.Value: SdtTerms.OpenEhr, CodeString: { } code } phrase }
        && phrase.GetType() == typeof(CodePhrase)
        && phrase.TerminologyId.GetType() == typeof(TerminologyId)
        && writer.OnlyHandled(phrase, PhraseMembers)
        && ResolveMode(display, writer.Scope) is { DefiningCode.CodeString: var resolved }
        && resolved == code
            ? display
            : null;

    /// <summary>Writes the inlined performer: an identified or related party with an identity, its identifiers complete.</summary>
    private static bool WritePerformer(PartyProxy? performer, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        bool related = performer?.GetType() == typeof(PartyRelated);
        if (performer is not PartyIdentified party
            || !(related || performer.GetType() == typeof(PartyIdentified))
            || !writer.OnlyHandled(performer, related ? RelatedMembers : IdentifiedMembers)
            || party is { Name: null, ExternalRef: null, Identifiers: null or [] }
            || party is PartyRelated { Relationship: null })
        {
            return false;
        }

        writer.String(at, "name", party.Name);
        if (!SdtPartyReferences.Write(party.ExternalRef, "performer", writer, at))
        {
            return false;
        }

        for (int index = 0; index < (party.Identifiers?.Count ?? 0); index++)
        {
            if (party.Identifiers![index] is not { Id: not null } identifier || identifier.GetType() != typeof(DvIdentifier))
            {
                return false;
            }

            string position = ":" + index.ToString(CultureInfo.InvariantCulture);
            writer.String(at, IdentifierId + position, identifier.Id);
            writer.String(at, IdentifierIssuer + position, identifier.Issuer);
            writer.String(at, IdentifierAssigner + position, identifier.Assigner);
            writer.String(at, IdentifierType + position, identifier.Type);
        }

        if (party is PartyRelated { Relationship: { } relationship })
        {
            writer.Value(at.Then(RelationshipStep, false), relationship, SdtPartyCodec.RelationshipSlot);
        }

        return true;
    }
}
