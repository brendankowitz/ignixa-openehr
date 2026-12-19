// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// The whole identity of an EHR subject link: its <see cref="SubjectKey"/> (<c>EHR_STATUS.subject.external_ref.namespace</c>
/// and <c>.id.value</c>), the <c>GENERIC_ID</c> scheme of <c>external_ref.id</c> and the party type
/// (<c>external_ref.type</c>). Two links with the same key but another scheme or party type name different parties (a
/// FHIR logical id and a medical record number, say). Every part is non-empty, and the parts compare ordinally, including
/// trailing whitespace.
/// </summary>
public sealed record SubjectLinkIdentity
{
    /// <summary>The <c>GENERIC_ID</c> scheme of a FHIR Patient link: the id value is the Patient's logical id.</summary>
    public const string FhirPatientScheme = "fhir";

    /// <summary>The party type (<c>PARTY_REF.type</c>) of a FHIR Patient link.</summary>
    public const string FhirPatientPartyType = "PERSON";

    /// <summary>The FHIR resource type of the source a FHIR Patient link names (<see cref="FhirPatientSource"/>).</summary>
    public const string FhirPatientResourceType = "Patient";

    /// <summary>Initializes a new instance of the <see cref="SubjectLinkIdentity"/> class.</summary>
    /// <exception cref="ArgumentException"><paramref name="scheme"/> or <paramref name="partyType"/> is empty.</exception>
    /// <exception cref="ArgumentNullException">A part is null.</exception>
    public SubjectLinkIdentity(SubjectKey key, string scheme, string partyType)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrEmpty(scheme);
        ArgumentException.ThrowIfNullOrEmpty(partyType);
        Key = key;
        Scheme = scheme;
        PartyType = partyType;
    }

    /// <summary>Gets the subject key: the external reference namespace and id value.</summary>
    public SubjectKey Key { get; }

    /// <summary>Gets the <c>GENERIC_ID</c> scheme of the external reference id.</summary>
    public string Scheme { get; }

    /// <summary>Gets the external reference type (the party type).</summary>
    public string PartyType { get; }

    /// <summary>
    /// Gets the FHIR Patient this link names, as the source resource key ingestion uses for it, or null when it is not a
    /// FHIR Patient link (scheme <see cref="FhirPatientScheme"/> and party type <see cref="FhirPatientPartyType"/>,
    /// ordinal): the endpoint is the namespace (the FHIR source's base URL, which FHIR ingestion writes as the namespace),
    /// the resource type is <c>Patient</c> and the logical id is the id value. A physical delete of the EHR keeps its
    /// digest, so a later re-ingest of that Patient can be recognised.
    /// </summary>
    public SourceResourceKey? FhirPatientSource =>
        string.Equals(Scheme, FhirPatientScheme, StringComparison.Ordinal)
        && string.Equals(PartyType, FhirPatientPartyType, StringComparison.Ordinal)
            ? new SourceResourceKey(Key.Namespace, FhirPatientResourceType, Key.Id)
            : null;

    /// <summary>
    /// Reads the whole link of an EHR with <paramref name="status"/>, as <see cref="SubjectKey.TryFromEhrStatus"/> reads its
    /// key, which this is derived with, so the two never disagree on the key.
    /// </summary>
    /// <param name="status">The EHR_STATUS.</param>
    /// <param name="link">
    /// The link; null when the status names no subject key (no external reference), or when its external reference id is
    /// not a <c>GENERIC_ID</c> with a non-empty scheme or the reference has no type. A link that is null never matches a
    /// stated identity.
    /// </param>
    /// <returns>False exactly when <see cref="SubjectKey.TryFromEhrStatus"/> is: the external reference lacks a namespace or id value.</returns>
    public static bool TryFromEhrStatus(EhrStatus status, out SubjectLinkIdentity? link)
    {
        link = null;
        if (!SubjectKey.TryFromEhrStatus(status, out SubjectKey? key))
        {
            return false;
        }

        PartyRef? externalRef = status.Subject?.ExternalRef;
        if (key is not null
            && externalRef is { Id: GenericId { Scheme: { Length: > 0 } scheme }, Type: { Length: > 0 } partyType })
        {
            link = new SubjectLinkIdentity(key, scheme, partyType);
        }

        return true;
    }
}
