// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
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
/// <c>originating_system_audit.subject</c> is the Patient the COMPOSITION was committed for, in the EHR subject's shape
/// (<see cref="FhirSubjectReference.ForPatient"/>). It is written in the same commit as the source version's receipt, so
/// it is the durable record of which Patient that receipt was committed for: an EHR can be relinked to another subject
/// later, its contributions staying in it (<see cref="IsForSubject"/>).
/// </remarks>
internal static class FhirSourceFeederAudit
{
    /// <summary>The <c>DV_IDENTIFIER.type</c> of a FHIR resource reference.</summary>
    public const string IdentifierType = "fhir-resource";

    /// <summary>
    /// Creates the feeder audit of <paramref name="logicalId"/> (and <paramref name="versionId"/>) of the source at
    /// <paramref name="sourceBaseUrl"/>, committed for the Patient <paramref name="patient"/> of that source.
    /// </summary>
    public static FeederAudit Create(string sourceBaseUrl, string resourceType, string logicalId, string? versionId, string patient)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceBaseUrl);
        ArgumentException.ThrowIfNullOrEmpty(resourceType);
        ArgumentException.ThrowIfNullOrEmpty(logicalId);
        string reference = string.IsNullOrEmpty(versionId)
            ? $"{resourceType}/{logicalId}"
            : $"{resourceType}/{logicalId}/_history/{versionId}";
        return new FeederAudit
        {
            OriginatingSystemAudit = new FeederAuditDetails
            {
                SystemId = sourceBaseUrl,
                Subject = FhirSubjectReference.ForPatient(sourceBaseUrl, patient),
            },
            OriginatingSystemItemIds = [new DvIdentifier { Issuer = sourceBaseUrl, Id = reference, Type = IdentifierType }],
        };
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
