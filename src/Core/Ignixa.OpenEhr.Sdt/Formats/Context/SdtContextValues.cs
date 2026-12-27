// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// Every supplied <c>ctx/</c> family decoded and checked once, before any is applied (design section 5): shadowed and
/// unused values are validated too. Parties, references, links and participations are read with the same descriptors
/// as explicit fields, a composer and provider from their short forms, compact participation identifiers with the
/// compact identifier parser. Each value here is a prototype that resolution copies per target.
/// </summary>
internal sealed class SdtContextValues
{
    private static readonly FrozenSet<string> IdentifierParts = FrozenSet.Create(StringComparer.Ordinal, "issuer", "assigner", "id", "type");
    private static readonly SdtValueShape IdentifierShape = new([], [], IdentifierParts.Select(part => "|" + part));

    private SdtContextValues()
    {
    }

    public string? Territory { get; private init; }

    public PartyProxy? Composer { get; private init; }

    public bool ComposerSelf { get; private init; }

    public ObjectRef? WorkflowId { get; private init; }

    public List<Participation>? Participations { get; private init; }

    public PartyIdentified? Facility { get; private init; }

    public string? Time { get; private init; }

    public string? HistoryOrigin { get; private init; }

    public string? ActionTime { get; private init; }

    public string? EndTime { get; private init; }

    public string? Location { get; private init; }

    public DvCodedText? Setting { get; private init; }

    /// <summary>Gets a value indicating whether <see cref="Setting"/> was taken as <c>local</c> from a template list without a terminology.</summary>
    public bool SettingAssumesTerminology { get; private init; }

    public DvParsable? ActivityTiming { get; private init; }

    public PartyIdentified? Provider { get; private init; }

    public string? CurrentState { get; private init; }

    public DvText? Narrative { get; private init; }

    public List<Link>? Links { get; private init; }

    /// <summary>Decodes every supplied family; <paramref name="settingNode"/> is the template's setting node, if any, whose codes a setting resolves against.</summary>
    public static SdtContextValues Read(SdtContextFields fields, SdtValueScope scope, WebTemplateNode? settingNode, bool inDefaultLanguage)
    {
        bool self = fields.Flag("composer_self", scope) ?? false;
        string? text = fields.Text("setting", scope);
        bool settingAssumed = false;
        DvCodedText? setting = text is null
            ? null
            : SdtContextTerms.Resolve(text, settingNode, SdtContextTerms.SettingGroup, SdtContextTerms.OtherCare, scope, inDefaultLanguage, out settingAssumed)
                ?? throw Unresolved(fields.Ordinal("setting"));
        return new SdtContextValues
        {
            Territory = fields.Identifier("territory", scope),
            Composer = ReadComposer(fields, scope, self),
            ComposerSelf = self,
            WorkflowId = fields.Input("work_flow_id") is { } workflow ? (ObjectRef)SdtValueCodec.Read(workflow, Slot("ENTRY", "workflow_id", "OBJECT_REF"), scope) : null,
            Participations = ReadParticipations(fields, scope),
            Facility = fields.Input("health_care_facility") is { } facility
                ? (PartyIdentified)SdtValueCodec.Read(facility, Slot("EVENT_CONTEXT", "health_care_facility", "PARTY_IDENTIFIED"), scope)
                : null,
            Time = fields.DateTime("time", scope),
            HistoryOrigin = fields.DateTime("history_origin", scope),
            ActionTime = fields.DateTime("action_time", scope),
            EndTime = fields.DateTime("end_time", scope),
            Location = fields.Text("location", scope),
            Setting = setting,
            SettingAssumesTerminology = settingAssumed,
            ActivityTiming = fields.Text("activity_timing", scope) is { } timing ? new DvParsable { Value = timing, Formalism = "timing" } : null,
            Provider = Party(fields, scope, "provider_name", "provider_id", "provider"),
            CurrentState = fields.Text("action_ism_transition_current_state", scope),
            Narrative = fields.Text("instruction_narrative", scope) is { } narrative ? new DvText { Value = narrative } : null,
            Links = ReadLinks(fields, scope),
        };
    }

    /// <summary>A refusal of a short form no source resolves (<c>unresolved-term</c>) at the context field.</summary>
    public static SdtRefusalException Unresolved(int? ordinal) =>
        SdtRefusals.Refuse(SdtIssueCodes.UnresolvedTerm, SdtIssueCodes.UnresolvedTermMessage, ordinal, SdtIssueCodes.RootPath);

    private static SdtValueSlot Slot(string owner, string attribute, string type) => SdtValueSlot.Of(RmTypeRegistry.Get(owner).FindAttribute(attribute)!, type)!;

    /// <summary>The composer of <c>ctx/composer_*</c> (Simplified Formats 6.1); a self composer has no name (<c>conflict</c>).</summary>
    private static PartyProxy? ReadComposer(SdtContextFields fields, SdtValueScope scope, bool self)
    {
        if (self && fields.Has("composer_name"))
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.Conflict, SdtIssueCodes.ConflictMessage, Math.Max(fields.Ordinal("composer_name")!.Value, fields.Ordinal("composer_self")!.Value));
        }

        return self
            ? new PartySelf { ExternalRef = Reference(fields, scope, "composer_id", "composer") }
            : Party(fields, scope, "composer_name", "composer_id", "composer");
    }

    /// <summary>An identified party of a name and an id family, or <see langword="null"/> when neither was supplied.</summary>
    private static PartyIdentified? Party(SdtContextFields fields, SdtValueScope scope, string name, string id, string role)
    {
        string? text = fields.Text(name, scope);
        PartyRef? reference = Reference(fields, scope, id, role);
        return text is null && reference is null ? null : new PartyIdentified { Name = text, ExternalRef = reference };
    }

    /// <summary>The external reference of an id family, completed from <c>ctx/id_namespace</c> (required) and <c>ctx/id_scheme</c>.</summary>
    private static PartyRef? Reference(SdtContextFields fields, SdtValueScope scope, string family, string role, int index = -1)
    {
        if (fields.Text(family, scope, index) is not { } id)
        {
            return null;
        }

        int ordinal = fields.Fields(family, index)[0].Ordinal;
        return SdtPartyReferences.Create(id, scope.References.TakeNamespace(), scope.References.TakeScheme(), role, SdtIssueCodes.RootPath, ordinal, scope)
            ?? throw SdtRefusals.Refuse(SdtIssueCodes.MissingRequired, SdtIssueCodes.MissingRequiredMessage, ordinal);
    }

    private static List<Link>? ReadLinks(SdtContextFields fields, SdtValueScope scope)
    {
        IReadOnlyList<int> indices = fields.Indices("link");
        if (indices.Count == 0)
        {
            return null;
        }

        SdtValueSlot slot = Slot("LOCATABLE", "links", "LINK");
        return [.. indices.Select(index => (Link)SdtValueCodec.Read(fields.Input("link", index)!, slot, scope))];
    }

    /// <summary>One participation per index of the <c>participation_*</c> families (Simplified Formats 6.5); each needs a function and a performer.</summary>
    private static List<Participation>? ReadParticipations(SdtContextFields fields, SdtValueScope scope)
    {
        string[] families = ["participation_name", "participation_function", "participation_mode", "participation_id", "participation_identifiers"];
        IReadOnlyList<int> indices = fields.Indices(families);
        if (indices.Count == 0)
        {
            return null;
        }

        var participations = new List<Participation>(indices.Count);
        foreach (int index in indices)
        {
            scope.Ledger.ChargeWork(families.Length);
            int highest = families.SelectMany(family => fields.Fields(family, index)).Max(field => field.Ordinal);
            string? mode = fields.Text("participation_mode", scope, index);
            var performer = new PartyIdentified
            {
                Name = fields.Text("participation_name", scope, index),
                ExternalRef = Reference(fields, scope, "participation_id", "performer", index),
                Identifiers = Identifiers(fields, scope, index),
            };

            participations.Add(new Participation
            {
                Function = new DvText { Value = fields.Text("participation_function", scope, index) ?? throw Missing(highest) },
                Mode = mode is null
                    ? null
                    : SdtParticipationCodec.ResolveMode(mode, scope) ?? throw Unresolved(fields.Fields("participation_mode", index)[0].Ordinal),
                Performer = performer is { Name: null, ExternalRef: null, Identifiers: null } ? throw Missing(highest) : performer,
            });
        }

        return participations;
    }

    /// <summary>
    /// The identifiers of participation <paramref name="index"/>: compact rows (<c>issuer::assigner::id::type;...</c>) or
    /// <c>|issuer:j</c>, <c>|assigner:j</c>, <c>|id:j</c> and <c>|type:j</c>, never both (<c>conflict</c>).
    /// </summary>
    private static List<DvIdentifier>? Identifiers(SdtContextFields fields, SdtValueScope scope, int index)
    {
        IReadOnlyList<SdtStagedContextField> all = fields.Fields("participation_identifiers", index);
        SdtStagedContextField? compact = all.FirstOrDefault(field => field.Suffixes.IsEmpty);
        SdtStagedContextField[] parts = [.. all.Where(field => !field.Suffixes.IsEmpty)];
        if (compact is not null && parts.Length > 0)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.Conflict, SdtIssueCodes.ConflictMessage, all.Max(field => field.Ordinal));
        }

        if (compact is not null)
        {
            return Compact(compact, scope);
        }

        if (parts.Length == 0)
        {
            return null;
        }

        SdtValueInput input = SdtValueInput.FromContext(parts, SdtIssueCodes.RootPath, scope.Ledger);
        input.Expect(IdentifierShape);
        int count = input.IndexedCount(IdentifierParts, "identifiers", scope.Ledger);
        scope.Ledger.ChargeWork(count);
        return [.. Enumerable.Range(0, count).Select(row => Identifier(input, row, scope))];
    }

    private static DvIdentifier Identifier(SdtValueInput input, int row, SdtValueScope scope)
    {
        string position = ":" + row.ToString(CultureInfo.InvariantCulture);
        return new DvIdentifier
        {
            Id = SdtScalars.String(input, "|id" + position, scope) ?? throw input.Missing(),
            Issuer = SdtScalars.String(input, "|issuer" + position, scope),
            Assigner = SdtScalars.String(input, "|assigner" + position, scope),
            Type = SdtScalars.String(input, "|type" + position, scope),
        };
    }

    /// <summary>
    /// Parses compact identifier rows, debiting the grammar's work as it reads, so a long list under a small work limit is
    /// refused before its tokens and rows are built; a parser refusal keeps its fixed code, kind and span, at the field's
    /// property visit.
    /// </summary>
    private static List<DvIdentifier> Compact(SdtStagedContextField field, SdtValueScope scope)
    {
        SdtValueInput input = SdtValueInput.FromContext([field], SdtIssueCodes.RootPath, scope.Ledger);
        string text = SdtScalars.String(input, SdtValueShape.Bare, scope)!;
        SdtLedger ledger = scope.Ledger;
        int ordinal = field.Ordinal;
        FlatIdentifierListParseResult parsed = FlatIdentifierListParser.Parse(text, scope.Options, units => ledger.ChargeWork(units, ordinal));
        if (parsed.List is not { } list)
        {
            throw SdtRefusals.AtField(parsed.Issue!, field.Ordinal);
        }

        scope.Ledger.ChargeWork(list.Rows.Length, field.Ordinal);
        return [.. list.Rows.Select(Row)];
    }

    private static DvIdentifier Row(FlatIdentifierRow row) => new() { Issuer = row.Issuer, Assigner = row.Assigner, Id = row.Id, Type = row.Type };

    private static SdtRefusalException Missing(int ordinal) =>
        SdtRefusals.Refuse(SdtIssueCodes.MissingRequired, SdtIssueCodes.MissingRequiredMessage, ordinal);
}
