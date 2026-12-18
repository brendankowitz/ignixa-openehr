// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// The outcome of <see cref="IOpenEhrUnitOfWork.CommitAsync"/>. Every case other than <see cref="Committed"/> is a
/// failed precondition: nothing from the contribution or the ingestion write was applied.
/// </summary>
public abstract record CommitResult
{
    // Closed hierarchy: only the nested records derive from this type.
    private CommitResult()
    {
    }

    /// <summary>The contribution (and any ingestion write) was applied.</summary>
    public sealed record Committed(ContributionRecord Contribution) : CommitResult;

    /// <summary>
    /// An update's expected preceding version is not the latest. <paramref name="LatestVersionUid"/> is the latest
    /// version. The HTTP status depends on the request (a failed <c>If-Match</c> on a direct update, a conflict in a
    /// contribution), so it is the Application's to map, not the store's.
    /// </summary>
    public sealed record VersionConflict(Guid VersionedObjectUid, ObjectVersionId LatestVersionUid) : CommitResult;

    /// <summary>
    /// A delete's expected preceding version is not the latest. <paramref name="LatestVersionUid"/> is the latest
    /// version. This is checked before <see cref="AlreadyDeleted"/>: a stale delete is NotLatest even when the latest
    /// version is itself a deletion.
    /// </summary>
    public sealed record NotLatest(Guid VersionedObjectUid, ObjectVersionId LatestVersionUid) : CommitResult;

    /// <summary>
    /// A delete names the latest version as its expected preceding version, but that version is already a deletion
    /// (lifecycle state <see cref="OpenEhrTerms.LifecycleDeleted"/>), so there is nothing to delete.
    /// <paramref name="LatestVersionUid"/> is that deleted latest version. Checked after the stale check (see
    /// <see cref="NotLatest"/>) and after the commit-time check: a delete committed earlier than the deletion it names
    /// throws <see cref="ArgumentException"/> instead. The Application answers it as invalid input (HTTP 400, "already deleted").
    /// </summary>
    public sealed record AlreadyDeleted(Guid VersionedObjectUid, ObjectVersionId LatestVersionUid) : CommitResult;

    /// <summary>An update or delete targets a versioned object that does not exist in the EHR.</summary>
    public sealed record VersionedObjectNotFound(Guid VersionedObjectUid) : CommitResult;

    /// <summary>
    /// A create targets a versioned object uid that already exists. Versioned object uids are unique per tenant, not
    /// per EHR, so a uid used by another EHR of the tenant is taken too; the same uid in another tenant is unrelated.
    /// </summary>
    public sealed record VersionedObjectAlreadyExists(Guid VersionedObjectUid) : CommitResult;

    /// <summary>The contribution is for an EHR that does not exist in the tenant (and no new EHR was given).</summary>
    public sealed record EhrNotFound(Guid EhrId) : CommitResult;

    /// <summary>A new EHR was given with an EHR id that already exists in the tenant.</summary>
    public sealed record EhrAlreadyExists(Guid EhrId) : CommitResult;

    /// <summary>
    /// The contribution ingests a FHIR source a physical delete erased (<see cref="IPhysicalDelete"/>), so nothing was
    /// applied (but the removal of the refused version's own Pending or Failed receipt, if any): the ingestion's receipt
    /// names a source version whose version digest, or whose source's resource digest, a tombstone keeps; or the
    /// contribution's <see cref="ContributionWrite.IngestedSource"/> is a source whose resource digest is kept; or it is a
    /// FHIR writer's (it carries an ingestion write or an <see cref="ContributionWrite.IngestedSource"/>, or states a
    /// <see cref="ContributionWrite.ExpectedSubjectLink"/>) and creates a new EHR whose EHR_STATUS names a FHIR Patient
    /// link whose Patient's resource digest is kept. <paramref name="Key"/> is the source refused. Only a store that
    /// implements <see cref="IPhysicalDelete"/> keeps tombstones, so only such a store answers it; it is checked first of
    /// the preconditions (see <see cref="IPhysicalDelete"/>).
    /// </summary>
    public sealed record SourcePurged(SourceResourceKey Key) : CommitResult;

    /// <summary>Another EHR in the tenant is already linked to the subject.</summary>
    public sealed record SubjectAlreadyLinked(SubjectKey Subject, Guid ExistingEhrId) : CommitResult;

    /// <summary>
    /// The contribution states a <see cref="ContributionWrite.ExpectedSubject"/> (and possibly the whole
    /// <see cref="ContributionWrite.ExpectedSubjectLink"/>), and EHR <paramref name="EhrId"/> is not linked to it: another
    /// write changed the EHR's subject (its key, or the link's scheme or party type) after the writer looked it up (or, for
    /// a new EHR, the EHR_STATUS it is created with names another subject). The subject is not repeated: it identifies a
    /// patient.
    /// </summary>
    public sealed record SubjectLinkMismatch(Guid EhrId) : CommitResult;

    /// <summary>An update or delete names a kind different from the stored versioned object's kind.</summary>
    public sealed record KindMismatch(Guid VersionedObjectUid) : CommitResult;

    /// <summary>The ingestion write's receipt is already <see cref="ReceiptState.Committed"/>.</summary>
    public sealed record ReceiptAlreadyCommitted(SourceVersionKey Key) : CommitResult;

    /// <summary>
    /// The ingestion write states an <see cref="IngestionWrite.ExpectedAssociation"/>, and the stored association of its
    /// receipt's resource is not the expected one: another write created or replaced it after the writer read it.
    /// <paramref name="CurrentAssociation"/> is the stored association, or null when none exists. Checked after
    /// <see cref="ReceiptAlreadyCommitted"/>, so a replay of a committed receipt is <see cref="ReceiptAlreadyCommitted"/>
    /// whatever its precondition, and a write that fails another precondition reports that one; only
    /// <see cref="TemplateChanged"/> is checked after it.
    /// </summary>
    public sealed record AssociationConflict(SourceAssociation? CurrentAssociation) : CommitResult;

    /// <summary>
    /// The contribution uid is already used by a contribution of the tenant (to any EHR). Contribution uids are unique
    /// per tenant; the same uid in another tenant is unrelated.
    /// </summary>
    public sealed record ContributionAlreadyExists(Guid ContributionUid) : CommitResult;

    /// <summary>
    /// The contribution writes a composition or a FOLDER, so it requires a modifiable EHR
    /// (<see cref="ContributionWrite.RequiresModifiableEhr"/>), but the EHR's latest EHR_STATUS before the contribution
    /// (for a new EHR, the EHR_STATUS it is created with) has <c>is_modifiable</c> false.
    /// </summary>
    public sealed record EhrNotModifiable(Guid EhrId) : CommitResult;

    /// <summary>
    /// The contribution creates a FOLDER in EHR <paramref name="EhrId"/>, which already has a directory (see
    /// <see cref="IFolderStore"/>), also when that directory's latest version is a deletion. Checked with the version's
    /// own preconditions, before <see cref="VersionedObjectAlreadyExists"/>, so a create reusing the directory's own uid
    /// answers this too. The Application answers it 409.
    /// </summary>
    public sealed record DirectoryAlreadyExists(Guid EhrId) : CommitResult;

    /// <summary>
    /// The contribution states <see cref="ContributionWrite.ExpectedTemplates"/>, and the template
    /// <paramref name="TemplateId"/> of that map no longer has the stated revision: another request replaced or deleted it
    /// after the writer validated the contribution's COMPOSITIONs against it. Checked last, after every other precondition
    /// (<see cref="AssociationConflict"/> included), so a commit that also fails another precondition reports that one. The
    /// writer refreshes the template and validates again.
    /// </summary>
    public sealed record TemplateChanged(string TemplateId) : CommitResult;
}
