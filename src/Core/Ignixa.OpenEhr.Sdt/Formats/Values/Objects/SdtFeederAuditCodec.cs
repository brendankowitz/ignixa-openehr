// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// <c>FEEDER_AUDIT</c> and <c>FEEDER_AUDIT_DETAILS</c> (Simplified Formats 5.10, 5.11). The audit has
/// <c>/originating_system_item_id:i</c> and <c>/feeder_system_item_id:i</c> identifiers, its original content as a
/// parsable at <c>/original_content</c> or a multimedia at <c>/original_content_multimedia</c> (not both), and the
/// required <c>/originating_system_audit</c> and optional <c>/feeder_system_audit</c> details. Details have
/// <c>|system_id</c> (required), <c>|version_id</c>, <c>|time</c> (a date-time), and the <c>/subject</c> party,
/// <c>/provider</c> and <c>/location</c> identified parties; their other details need a fragment of the details.
/// </summary>
internal static class SdtFeederAuditCodec
{
    private const string OriginatingIds = "originating_system_item_id";
    private const string FeederIds = "feeder_system_item_id";
    private const string Parsable = "original_content";
    private const string Multimedia = "original_content_multimedia";
    private const string OriginatingAudit = "originating_system_audit";
    private const string FeederAudit = "feeder_system_audit";
    private const string DetailsType = "FEEDER_AUDIT_DETAILS";
    private const string SystemId = "|system_id";
    private const string VersionId = "|version_id";
    private const string Time = "|time";

    private static readonly SdtValueShape AuditShape = new([], [OriginatingIds, FeederIds, Parsable, Multimedia, OriginatingAudit, FeederAudit]);
    private static readonly SdtValueShape DetailsShape = new([SystemId, VersionId, Time], ["subject", "provider", "location"]);

    private static readonly FrozenSet<string> AuditMembers = FrozenSet.Create(
        StringComparer.Ordinal, "originating_system_item_ids", "feeder_system_item_ids", "original_content", "originating_system_audit", "feeder_system_audit");

    private static readonly FrozenSet<string> DetailsMembers = FrozenSet.Create(StringComparer.Ordinal, "system_id", "location", "subject", "provider", "time", "version_id");
    private static readonly FrozenSet<string> TimeMembers = FrozenSet.Create(StringComparer.Ordinal, "value");

    public static object ReadAudit(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(AuditShape);
        SdtValueInput? parsable = input.Child(Parsable, "original_content");
        SdtValueInput? multimedia = input.Child(Multimedia, "original_content");
        if (parsable is not null && multimedia is not null)
        {
            throw input.Conflict(Math.Max(parsable.Ordinal, multimedia.Ordinal));
        }

        return new FeederAudit
        {
            OriginatingSystemItemIds = Identifiers(input, OriginatingIds, "originating_system_item_ids", slot, scope),
            FeederSystemItemIds = Identifiers(input, FeederIds, "feeder_system_item_ids", slot, scope),
            OriginalContent = (parsable ?? multimedia) is { } content
                ? (DvEncapsulated)SdtValueCodec.Read(content, slot.Member("original_content", parsable is null ? "DV_MULTIMEDIA" : "DV_PARSABLE"), scope)
                : null,
            OriginatingSystemAudit = input.Child(OriginatingAudit, "originating_system_audit") is { } originating
                ? (FeederAuditDetails)SdtValueCodec.Read(originating, slot.Member("originating_system_audit", DetailsType), scope)
                : throw input.Missing(),
            FeederSystemAudit = input.Child(FeederAudit, "feeder_system_audit") is { } feeder
                ? (FeederAuditDetails)SdtValueCodec.Read(feeder, slot.Member("feeder_system_audit", DetailsType), scope)
                : null,
        };
    }

    public static object ReadDetails(SdtValueInput input, SdtValueSlot slot, SdtValueScope scope)
    {
        input.Expect(DetailsShape);
        var details = new FeederAuditDetails
        {
            SystemId = SdtScalars.String(input, SystemId, scope) ?? throw input.Missing(),
            VersionId = SdtScalars.String(input, VersionId, scope),
        };

        if (input.Field(Time) is { } time)
        {
            string text = SdtScalars.String(time, input, scope);
            scope.Ledger.ChargeWork(1 + Fields.SdtLedger.ScanUnits(text.Length), time.Ordinal);
            details.Time = Iso8601DateTime.TryParse(text, out _) ? new DvDateTime { Value = text } : throw input.Invalid(time);
        }

        details.Subject = Party(input, "subject", "PARTY_PROXY", slot, scope);
        details.Provider = (PartyIdentified?)Party(input, "provider", "PARTY_IDENTIFIED", slot, scope);
        details.Location = (PartyIdentified?)Party(input, "location", "PARTY_IDENTIFIED", slot, scope);
        return details;
    }

    public static bool WriteAudit(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(FeederAudit) || !writer.OnlyHandled(value, AuditMembers))
        {
            return false;
        }

        var audit = (FeederAudit)value;
        string? content = audit.OriginalContent switch
        {
            null => null,
            DvParsable when audit.OriginalContent.GetType() == typeof(DvParsable) => Parsable,
            DvMultimedia when audit.OriginalContent.GetType() == typeof(DvMultimedia) => Multimedia,
            _ => string.Empty,
        };

        if (audit.OriginatingSystemAudit is null
            || content is { Length: 0 }
            || !WriteIdentifiers(audit.OriginatingSystemItemIds, OriginatingIds, slot, writer, at)
            || !WriteIdentifiers(audit.FeederSystemItemIds, FeederIds, slot, writer, at))
        {
            return false;
        }

        if (content is not null)
        {
            writer.Value(at.Then(content, false), audit.OriginalContent, slot.Member("original_content", content == Parsable ? "DV_PARSABLE" : "DV_MULTIMEDIA"));
        }

        writer.Value(at.Then(OriginatingAudit, false), audit.OriginatingSystemAudit, slot.Member("originating_system_audit", DetailsType));
        writer.Value(at.Then(FeederAudit, false), audit.FeederSystemAudit, slot.Member("feeder_system_audit", DetailsType));
        return true;
    }

    public static bool WriteDetails(object value, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(FeederAuditDetails) || !writer.OnlyHandled(value, DetailsMembers))
        {
            return false;
        }

        var details = (FeederAuditDetails)value;
        if (details.SystemId is not { } systemId || (details.Time is { } time && TimeText(time, writer) is null))
        {
            return false;
        }

        writer.String(at, "system_id", systemId);
        writer.String(at, "version_id", details.VersionId);
        writer.String(at, "time", details.Time is { } carried ? TimeText(carried, writer) : null);
        writer.Value(at.Then("subject", false), details.Subject, slot.Member("subject", "PARTY_PROXY"));
        writer.Value(at.Then("provider", false), details.Provider, slot.Member("provider", "PARTY_IDENTIFIED"));
        writer.Value(at.Then("location", false), details.Location, slot.Member("location", "PARTY_IDENTIFIED"));
        return true;
    }

    private static List<DvIdentifier>? Identifiers(SdtValueInput input, string key, string attribute, SdtValueSlot slot, SdtValueScope scope)
    {
        IReadOnlyList<SdtValueInput> items = input.Children(key, attribute, scope.Ledger);
        if (items.Count == 0)
        {
            return null;
        }

        SdtValueSlot item = slot.Member(attribute, "DV_IDENTIFIER");
        return [.. items.Select(identifier => (DvIdentifier)SdtValueCodec.Read(identifier, item, scope))];
    }

    private static PartyProxy? Party(SdtValueInput input, string key, string logicalType, SdtValueSlot slot, SdtValueScope scope) =>
        input.Child(key, key) is { } party ? (PartyProxy)SdtValueCodec.Read(party, slot.Member(key, logicalType), scope) : null;

    private static bool WriteIdentifiers(List<DvIdentifier>? identifiers, string step, SdtValueSlot slot, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        for (int index = 0; index < (identifiers?.Count ?? 0); index++)
        {
            if (identifiers![index] is not { } identifier)
            {
                return false;
            }

            writer.Value(at.Then(step, false, index), identifier, slot.Member(step == OriginatingIds ? "originating_system_item_ids" : "feeder_system_item_ids", "DV_IDENTIFIER"));
        }

        return true;
    }

    /// <summary>The text of a date-time that <c>|time</c> restores: exactly a date-time with only a lexically valid value.</summary>
    private static string? TimeText(DvDateTime time, SdtValueWriter writer)
    {
        if (time.GetType() != typeof(DvDateTime) || !writer.OnlyHandled(time, TimeMembers) || time.Value is not { } text)
        {
            return null;
        }

        writer.Scope.Ledger.ChargeWork(1 + Fields.SdtLedger.ScanUnits(text.Length));
        return Iso8601DateTime.TryParse(text, out _) ? text : null;
    }
}
