// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The openEHR party that stands for the Patient a FHIR source is about (ruling 5): <c>PARTY_SELF</c> whose
/// <c>external_ref</c> is a <c>PARTY_REF</c> of type <c>PERSON</c> in the namespace of the tenant's FHIR source base URL
/// (unchanged), identified by a <c>GENERIC_ID</c> holding the Patient's logical id in the <see cref="Scheme"/> scheme.
/// This is the EHR_STATUS subject shape <see cref="Domain.SubjectKey.TryFromEhrStatus"/> reads (namespace and
/// <c>id.value</c>), so the COMPOSITION subject and the EHR subject name the same key.
/// </summary>
public static class FhirSubjectReference
{
    /// <summary>The <c>GENERIC_ID</c> scheme of a FHIR logical id.</summary>
    public const string Scheme = SubjectLinkIdentity.FhirPatientScheme;

    /// <summary>The <c>PARTY_REF.type</c> of a Patient.</summary>
    public const string PartyType = SubjectLinkIdentity.FhirPatientPartyType;

    /// <summary>Creates the <c>PARTY_SELF</c> of the Patient <paramref name="logicalId"/> of the source at <paramref name="sourceBaseUrl"/>.</summary>
    public static PartySelf ForPatient(string sourceBaseUrl, string logicalId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceBaseUrl);
        ArgumentException.ThrowIfNullOrEmpty(logicalId);
        return new PartySelf
        {
            ExternalRef = new PartyRef
            {
                Namespace = sourceBaseUrl,
                Type = PartyType,
                Id = new GenericId { Value = logicalId, Scheme = Scheme },
            },
        };
    }

    /// <summary>
    /// Gets a value indicating whether <paramref name="subject"/> is a Patient link in the shape <see cref="ForPatient"/>
    /// writes: its external reference has the type <see cref="PartyType"/> and a <c>GENERIC_ID</c> in the
    /// <see cref="Scheme"/> scheme (both ordinal). Its namespace and id value are not compared: they are the subject key
    /// (<see cref="Domain.SubjectKey"/>), which a caller that found an EHR by its subject link already matched. A subject
    /// with the same key but another scheme (a medical record number, say) or party type names someone else.
    /// </summary>
    public static bool IsPatientLink(PartyProxy? subject) =>
        subject?.ExternalRef is { Type: PartyType, Id: GenericId { Scheme: Scheme } };

    /// <summary>
    /// The whole subject link <see cref="ForPatient"/> writes for the Patient whose key is <paramref name="patient"/> (the
    /// source base URL and the logical id): the <see cref="Scheme"/> scheme and the <see cref="PartyType"/> party type. A
    /// FHIR write states it as its commit's subject precondition (<see cref="Domain.Storage.ContributionWrite.ExpectedSubjectLink"/>),
    /// so the store refuses the commit when the EHR is no longer linked to exactly that Patient link.
    /// </summary>
    public static SubjectLinkIdentity PatientLink(SubjectKey patient) => new(patient, Scheme, PartyType);

    /// <summary>
    /// Gives every ENTRY of <paramref name="composition"/> (in its content and, recursively, its SECTIONs) whose subject is
    /// a <c>PARTY_SELF</c> without an external reference (the subject the construction context supplied) the subject
    /// <see cref="ForPatient"/> creates. An entry whose subject a mapping wrote otherwise (a <c>PARTY_RELATED</c>, or a
    /// <c>PARTY_SELF</c> with its own reference) is left as it is. Each entry gets its own instance.
    /// </summary>
    public static void LinkEntries(Composition composition, string sourceBaseUrl, string logicalId)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentException.ThrowIfNullOrEmpty(sourceBaseUrl);
        ArgumentException.ThrowIfNullOrEmpty(logicalId);
        LinkEntries(composition.Content, sourceBaseUrl, logicalId);
    }

    private static void LinkEntries(List<ContentItem>? items, string sourceBaseUrl, string logicalId)
    {
        foreach (ContentItem? item in items ?? [])
        {
            switch (item)
            {
                case Section section:
                    LinkEntries(section.Items, sourceBaseUrl, logicalId);
                    break;
                case Entry { Subject: PartySelf { ExternalRef: null } } entry:
                    entry.Subject = ForPatient(sourceBaseUrl, logicalId);
                    break;
            }
        }
    }
}
