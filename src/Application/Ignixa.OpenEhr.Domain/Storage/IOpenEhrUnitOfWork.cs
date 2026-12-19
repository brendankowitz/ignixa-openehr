// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Applies a contribution atomically. Implementations are registered as singletons, shared with the other storage ports
/// and called concurrently by the application's handlers: they must be thread-safe (see <see cref="ITemplateStore"/>).
/// A unit of work that is not an <see cref="IFolderStore"/> is never given a FOLDER version.
/// </summary>
public interface IOpenEhrUnitOfWork
{
    /// <summary>
    /// Validates and applies <paramref name="contribution"/> (the versions, the contribution record, any new EHR and
    /// subject link) together with the optional <paramref name="ingestion"/> bookkeeping, all or nothing. Stores that
    /// maintain a node index (SQL Server) derive the node rows from each <see cref="VersionWrite.Data"/> inside the same
    /// transaction. Every precondition is checked inside the same lock or transaction that applies the contribution, so
    /// a concurrent writer cannot invalidate a check before the write: the EHR exists (or not, for a new EHR); when
    /// <see cref="ContributionWrite.RequiresModifiableEhr"/> is set (the contribution writes a composition or a FOLDER), the EHR's
    /// latest EHR_STATUS before the contribution, or for a new EHR the EHR_STATUS it is created with, is modifiable; a
    /// stated <see cref="ContributionWrite.ExpectedSubject"/> is the subject the EHR is linked to (judged the same way),
    /// and a stated <see cref="ContributionWrite.ExpectedSubjectLink"/> is its whole link (a store that declares
    /// <see cref="IEnforcesSubjectLinkIdentity"/>);
    /// each expected preceding version is the latest (and a delete's latest version is not already a deletion,
    /// <see cref="CommitResult.AlreadyDeleted"/>, checked after the stale check); the subject links stay unique; and, last
    /// of all, after the ingestion's receipt and association checks, a stated <see cref="ContributionWrite.ExpectedTemplates"/>
    /// still names each template's stored revision (a store that declares <see cref="IEnforcesTemplateRevisions"/>;
    /// otherwise <see cref="CommitResult.TemplateChanged"/>), so a commit that fails any other precondition answers that one. An
    /// EHR_STATUS version links its EHR to the subject the stored status names (<see cref="SubjectKey.TryFromEhrStatus"/>),
    /// derived from the store's own snapshot of <see cref="VersionWrite.Data"/> (the same snapshot it stores), never by
    /// reading the caller's data again, so a caller changing its objects during the commit cannot make the uniqueness
    /// check or the link disagree with the stored status. The same snapshot's root uid must be the version uid (an
    /// OBJECT_VERSION_ID equal to <see cref="VersionWrite.Uid"/>, ADR 2612): the store refuses content naming another or
    /// no uid rather than storing it or restamping it. Commit times never run backwards: once the EHR is known (it exists,
    /// or for a new EHR does not yet) and a stated subject precondition has passed (a mismatch is answered first, as
    /// <see cref="CommitResult.SubjectLinkMismatch"/>), the contribution's and every version's <c>TimeCommitted</c> must not be earlier
    /// than the EHR's creation time (<see cref="NewEhrWrite.TimeCreated"/> for a new EHR), and once an update's or
    /// delete's expected preceding version is known to be the latest, its <c>TimeCommitted</c> must not be earlier than
    /// that version's (checked before <see cref="CommitResult.AlreadyDeleted"/>, so a backdated delete naming a latest
    /// version that is a deletion throws); equal times are allowed (<see cref="IVersionedObjectStore.GetVersionAtTimeAsync"/> tells versions
    /// committed at one instant apart by the higher version). Every audit, as the store captured it, names its record's
    /// commit time: each version's <see cref="VersionWrite.CommitAudit"/> <c>time_committed</c> names
    /// <see cref="VersionWrite.TimeCommitted"/>, and the contribution's <see cref="ContributionWrite.Audit"/> names
    /// <see cref="ContributionWrite.TimeCommitted"/>, as <see cref="AuditTimeCommitted.Matches"/> defines (the same instant,
    /// to the millisecond, with a zone offset); this is checked on the captures before any precondition. Every
    /// implementation, the SQL stores (task 16) included, must make this check by applying
    /// <see cref="AuditTimeCommitted.Matches"/> itself rather than restating the rule, so that every store agrees on which
    /// <c>time_committed</c> names which <c>TimeCommitted</c>; the shared unit-of-work contract tests pin it. A failed
    /// precondition is returned as a <see cref="CommitResult"/> and applies nothing; an exception (including one from
    /// serialising the payloads) applies nothing either. A store that implements <see cref="IPhysicalDelete"/> refuses a
    /// FHIR source a physical delete erased before every precondition (after the programmer-error checks made before them), as
    /// <see cref="CommitResult.SourcePurged"/>; <see cref="IPhysicalDelete"/> defines which contributions it checks.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="tenantId"/> is the default value; a new version's trunk number is not the latest plus one (or one
    /// for a create); the contribution or a version is committed earlier than its EHR was created, or a version earlier
    /// than the version it follows; a version's or the contribution's audit, as the store captured it, has a
    /// <c>time_committed</c> that does not name its <c>TimeCommitted</c> (<see cref="AuditTimeCommitted.Matches"/>); a
    /// versioned object's uid is inconsistent with its version uid; a version's content, as the store
    /// captured it, has a root uid that is missing, not an OBJECT_VERSION_ID, or not equal to the version uid; an
    /// EHR_STATUS was changed after its
    /// write was built so that its subject external reference lacks a namespace or id value; or the ingestion's
    /// association is for another EHR than the contribution's, or targets a versioned object that is neither in the
    /// contribution nor already in that EHR; or the contribution states a <see cref="ContributionWrite.ExpectedSubjectLink"/>
    /// without an <see cref="ContributionWrite.ExpectedSubject"/> equal to its key (checked by a store that declares
    /// <see cref="IEnforcesSubjectLinkIdentity"/>); or the contribution states <see cref="ContributionWrite.ExpectedTemplates"/>
    /// and one of its COMPOSITION versions, as the store captured it, names a template id that is not a key of that map
    /// (checked by a store that declares <see cref="IEnforcesTemplateRevisions"/>, before any precondition). (A contribution
    /// uid already used in the tenant is the typed
    /// <see cref="CommitResult.ContributionAlreadyExists"/>, since a client may supply it.)
    /// </exception>
    /// <exception cref="Purge.PurgeKeyUnavailableException">
    /// A store that implements <see cref="IPhysicalDelete"/> had to check an ingested source against a tenant that keeps a
    /// digest whose key id has no key (fail closed); nothing was applied.
    /// </exception>
    Task<CommitResult> CommitAsync(
        TenantId tenantId,
        ContributionWrite contribution,
        IngestionWrite? ingestion,
        CancellationToken cancellationToken);
}
