// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The <c>FEEDER_AUDIT</c> a committed COMPOSITION carries to name the FHIR resource it came from (ADR 2612 §10): the
/// originating system is the tenant's FHIR source (<c>originating_system_audit.system_id</c> its base URL, unchanged),
/// and the one originating item id is a <c>DV_IDENTIFIER</c> issued by that base URL whose id is the resource's relative
/// reference, versioned when the version is known (<c>{type}/{id}/_history/{versionId}</c>, else <c>{type}/{id}</c>),
/// of type <see cref="IdentifierType"/>. <c>FEEDER_AUDIT_DETAILS.system_id</c> and <c>DV_IDENTIFIER.id</c>, which the RM
/// makes mandatory, are always set.
/// </summary>
/// <remarks>
/// <para>
/// <c>originating_system_audit.subject</c> is the Patient the COMPOSITION was committed for, in the EHR subject's shape
/// (<see cref="FhirSubjectReference.ForPatient"/>). It is written in the same commit as the source version's receipt, so
/// it is the durable record of which Patient that receipt was committed for: an EHR can be relinked to another subject
/// later, its contributions staying in it (<see cref="IsForSubject"/>).
/// </para>
/// <para>
/// <c>originating_system_audit.time</c> is the instant the source version was made, when the committer knows it (the
/// FHIR sync job's history entry; <c>$commit</c> states none, so its audit has no time), as a <c>DV_DATE_TIME</c> in
/// <see cref="TimeFormat"/>. With the version id it orders the stored version against another version of the resource
/// (<see cref="SourceVersionOf"/>, <see cref="FhirSourceVersion"/>).
/// </para>
/// </remarks>
internal static class FhirSourceFeederAudit
{
    /// <summary>The <c>DV_IDENTIFIER.type</c> of a FHIR resource reference.</summary>
    public const string IdentifierType = "fhir-resource";

    /// <summary>The format of <c>originating_system_audit.time</c>: ISO 8601 with seven fractional digits and the offset, exact to the tick.</summary>
    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffffzzz";

    private const string HistorySegment = "/_history/";

    /// <summary>
    /// Creates the feeder audit of <paramref name="logicalId"/> (and <paramref name="versionId"/>) of the source at
    /// <paramref name="sourceBaseUrl"/>, committed for the Patient <paramref name="patient"/> of that source, with the
    /// instant the version was made when <paramref name="time"/> is given.
    /// </summary>
    public static FeederAudit Create(
        string sourceBaseUrl, string resourceType, string logicalId, string? versionId, string patient, DateTimeOffset? time = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceBaseUrl);
        ArgumentException.ThrowIfNullOrEmpty(resourceType);
        ArgumentException.ThrowIfNullOrEmpty(logicalId);
        string reference = string.IsNullOrEmpty(versionId)
            ? $"{resourceType}/{logicalId}"
            : $"{resourceType}/{logicalId}{HistorySegment}{versionId}";
        return new FeederAudit
        {
            OriginatingSystemAudit = new FeederAuditDetails
            {
                SystemId = sourceBaseUrl,
                Subject = FhirSubjectReference.ForPatient(sourceBaseUrl, patient),
                Time = time is { } instant ? new DvDateTime { Value = instant.ToString(TimeFormat, CultureInfo.InvariantCulture) } : null,
            },
            OriginatingSystemItemIds = [new DvIdentifier { Issuer = sourceBaseUrl, Id = reference, Type = IdentifierType }],
        };
    }

    /// <summary>
    /// The version of <paramref name="resource"/> that <paramref name="composition"/>'s feeder audit names as the one it
    /// was committed from: the audit's <c>originating_system_audit.system_id</c> is the resource's source endpoint and its
    /// one originating item id is a <c>fhir-resource</c> identifier issued by that endpoint whose id is
    /// <c>{type}/{id}/_history/{versionId}</c> of the resource, the version id a FHIR id
    /// (<see cref="FhirSourceVersion.IsId"/>, the grammar the sync job reads version ids with); with the audit's time when
    /// it has one. Null when the audit names no such version, has a version id that is not a FHIR id (even with a valid
    /// time), or has a time not in <see cref="TimeFormat"/>: a version that cannot be read is never guessed.
    /// </summary>
    public static FhirSourceVersion? SourceVersionOf(Composition composition, SourceResourceKey resource)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(resource);
        string prefix = $"{resource.ResourceType}/{resource.LogicalId}{HistorySegment}";
        if (composition.FeederAudit is not { OriginatingSystemAudit: { } details, OriginatingSystemItemIds: [{ Type: IdentifierType } item] }
            || !string.Equals(details.SystemId, resource.SourceEndpoint, StringComparison.Ordinal)
            || !string.Equals(item.Issuer, resource.SourceEndpoint, StringComparison.Ordinal)
            || item.Id is not { } id
            || !id.StartsWith(prefix, StringComparison.Ordinal)
            || !FhirSourceVersion.IsId(id[prefix.Length..]))
        {
            return null;
        }

        if (details.Time is null)
        {
            return new FhirSourceVersion(id[prefix.Length..], LastUpdated: null);
        }

        return DateTimeOffset.TryParseExact(details.Time.Value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset time)
            ? new FhirSourceVersion(id[prefix.Length..], time)
            : null;
    }

    /// <summary>
    /// Whether <paramref name="composition"/>'s feeder audit names <paramref name="subject"/> as the Patient it was
    /// committed for: its <c>originating_system_audit.subject.external_ref</c> namespace and id value equal the key's,
    /// ordinally. A COMPOSITION whose feeder audit names no subject is for no Patient.
    /// </summary>
    public static bool IsForSubject(Composition composition, SubjectKey subject)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(subject);
        PartyRef? named = composition.FeederAudit?.OriginatingSystemAudit?.Subject?.ExternalRef;
        return string.Equals(named?.Namespace, subject.Namespace, StringComparison.Ordinal)
            && string.Equals(named?.Id?.Value, subject.Id, StringComparison.Ordinal);
    }

    /// <summary>
    /// The Patient of the source at <paramref name="sourceBaseUrl"/> that <paramref name="composition"/>'s feeder audit
    /// names as the one it was committed for: its <c>originating_system_audit.subject</c> is a FHIR Patient link
    /// (<see cref="FhirSubjectReference.IsPatientLink"/>) in that namespace (ordinal) with an id. Null otherwise (no
    /// feeder audit, no subject, another shape or another source).
    /// </summary>
    public static SubjectKey? SubjectOf(Composition composition, string sourceBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentException.ThrowIfNullOrEmpty(sourceBaseUrl);
        PartyProxy? subject = composition.FeederAudit?.OriginatingSystemAudit?.Subject;
        return FhirSubjectReference.IsPatientLink(subject)
            && subject!.ExternalRef is { Namespace: { } named, Id.Value: { Length: > 0 } id }
            && string.Equals(named, sourceBaseUrl, StringComparison.Ordinal)
                ? new SubjectKey(named, id)
                : null;
    }
}
