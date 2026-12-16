// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// A contribution to commit atomically: one or more versions, each of a different versioned object. An EHR_STATUS
/// is created only together with its EHR, so a <see cref="NewEhr"/> write carries exactly one EHR_STATUS create
/// (for the same EHR id) and a write without it carries none. The shape is validated on construction.
/// </summary>
public sealed record ContributionWrite
{
    /// <summary>Initializes a new instance of the <see cref="ContributionWrite"/> class.</summary>
    /// <param name="uid">The contribution uid; unique within the tenant (a reused one is <see cref="CommitResult.ContributionAlreadyExists"/>).</param>
    /// <param name="ehrId">The EHR the contribution is committed to.</param>
    /// <param name="audit">
    /// The contribution audit; its <c>time_committed</c> must name <paramref name="timeCommitted"/> when the write is
    /// committed (<see cref="AuditTimeCommitted.Matches"/>; checked by the store on its capture, not here).
    /// </param>
    /// <param name="timeCommitted">
    /// When the contribution is committed, a whole millisecond; the store refuses a time earlier than the EHR's creation
    /// (equal is allowed).
    /// </param>
    /// <param name="versions">The versions, in commit order.</param>
    /// <param name="newEhr">The EHR to create with this contribution, or null for an existing EHR.</param>
    /// <exception cref="ArgumentException">
    /// The versions are empty, hold a null or repeat a versioned object, or the new-EHR rules are broken.
    /// </exception>
    public ContributionWrite(
        Guid uid,
        Guid ehrId,
        AuditDetails audit,
        DateTimeOffset timeCommitted,
        IReadOnlyList<VersionWrite> versions,
        NewEhrWrite? newEhr = null)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(versions);

        // The rules are checked on a private copy, which is what the write keeps: a caller changing its list later, or a
        // list that answers differently on each read, cannot turn a validated write into an invalid one. The copy is an
        // ImmutableArray because no cast of it reaches mutable storage (ReadOnlyCollection hands its backing array out
        // as ICollection.SyncRoot), so RequiresModifiableEhr, derived below, cannot go stale.
        ImmutableArray<VersionWrite> snapshot = [.. versions];
        if (snapshot.Length == 0)
        {
            throw new ArgumentException("A contribution needs at least one version.", nameof(versions));
        }

        if (snapshot.Any(v => v is null))
        {
            throw new ArgumentException("A contribution's versions must not be null.", nameof(versions));
        }

        if (snapshot.Select(v => v.VersionedObjectUid).Distinct().Count() != snapshot.Length)
        {
            throw new ArgumentException("A contribution can hold only one version per versioned object.", nameof(versions));
        }

        ValidateNewEhr(ehrId, snapshot, newEhr);
        Uid = uid;
        EhrId = ehrId;
        Audit = audit;
        TimeCommitted = timeCommitted;
        Versions = snapshot;
        NewEhr = newEhr;
        RequiresModifiableEhr = snapshot.Any(v => v.Kind == VersionedObjectKind.Composition);
    }

    /// <summary>Gets the contribution uid.</summary>
    public Guid Uid { get; }

    /// <summary>Gets the EHR the contribution is committed to.</summary>
    public Guid EhrId { get; }

    /// <summary>Gets the contribution audit.</summary>
    public AuditDetails Audit { get; }

    /// <summary>Gets when the contribution is committed.</summary>
    public DateTimeOffset TimeCommitted { get; }

    /// <summary>
    /// Gets the versions, in commit order: an immutable copy of the list given on construction, so neither the caller's
    /// list nor a cast of this one (including its non-generic <c>ICollection.SyncRoot</c>) can change the write.
    /// </summary>
    public IReadOnlyList<VersionWrite> Versions { get; }

    /// <summary>Gets the EHR to create with this contribution, or null for an existing EHR.</summary>
    public NewEhrWrite? NewEhr { get; }

    /// <summary>
    /// Gets a value indicating whether the EHR must be modifiable for the contribution to apply: true exactly when the
    /// contribution writes a COMPOSITION version, since <c>is_modifiable</c> governs everything in the EHR but its
    /// EHR_STATUS (a status-only contribution is allowed on an EHR that is not modifiable, and is how it is made
    /// modifiable again). It is derived from <see cref="Versions"/>, so no writer can leave it out. The store checks it
    /// in the same lock or transaction that applies the contribution, so a concurrent status change cannot slip in
    /// between the check and the write; when the EHR is not modifiable the commit returns
    /// <see cref="CommitResult.EhrNotModifiable"/> and applies nothing. The status in effect before the contribution's
    /// compositions decides: for an existing EHR that is its latest EHR_STATUS before this contribution (an EHR_STATUS
    /// version in the same contribution does not count); for a <see cref="NewEhr"/>, which has no earlier status, it is
    /// the EHR_STATUS the contribution creates it with.
    /// </summary>
    public bool RequiresModifiableEhr { get; }

    /// <summary>
    /// Gets the subject the EHR must be linked to for the contribution to apply, or null when the writer states no
    /// precondition, in which case the link is not checked (the behaviour of writes that predate the precondition). A
    /// writer that chose the EHR by its subject link states the subject it looked up, so a concurrent EHR_STATUS change
    /// that links the EHR to another subject cannot file the contribution under the wrong one.
    /// </summary>
    /// <remarks>
    /// The link in effect before the contribution decides, as for <see cref="RequiresModifiableEhr"/>: for an existing
    /// EHR it is the subject its latest EHR_STATUS before this contribution names (an EHR_STATUS version in the same
    /// contribution does not count; an EHR whose status names no subject is linked to none); for a <see cref="NewEhr"/>
    /// it is the subject the EHR_STATUS it is created with names. Subjects compare as <see cref="SubjectKey"/> does
    /// (ordinal). Every store must check a stated precondition in the same lock or transaction that applies the
    /// contribution, after <see cref="CommitResult.EhrNotFound"/> and <see cref="CommitResult.EhrAlreadyExists"/> and
    /// before every other precondition: on a mismatch it returns <see cref="CommitResult.SubjectLinkMismatch"/> and
    /// applies nothing (the ingestion write included). The commit-time checks that throw <see cref="ArgumentException"/>
    /// (a time earlier than the EHR's creation or than the version followed) come after it, so a backdated write whose
    /// stated subject mismatches answers <see cref="CommitResult.SubjectLinkMismatch"/>. The opt-in <c>SubjectLinkPreconditionContractTests</c> suite of the
    /// DataLayer test support is that obligation's test, and a store enforces the precondition once it subscribes to
    /// that suite. A store either declares that it enforces it (its unit of work is
    /// <see cref="IEnforcesCommitPreconditions"/>) or is never given it: a store that has not subscribed would ignore it,
    /// so the application states it only to a unit of work that declares the capability and refuses the operations that
    /// rely on it otherwise. The key alone does not tell apart links of another scheme or party type under the same key;
    /// a writer that relies on the link's shape states <see cref="ExpectedSubjectLink"/> too.
    /// </remarks>
    public SubjectKey? ExpectedSubject { get; init; }

    /// <summary>
    /// Gets the whole subject link the EHR must have for the contribution to apply (C-DOMAIN@2): its key, the
    /// <c>GENERIC_ID</c> scheme of <c>external_ref.id</c> and the party type (<c>external_ref.type</c>); or null when the
    /// writer states only <see cref="ExpectedSubject"/> (or nothing). A writer that chose the EHR by a link of a particular
    /// shape (FHIR <c>$commit</c> and the FHIR sync job, by the Patient's FHIR Patient link) states it, so a concurrent
    /// EHR_STATUS change of the link's scheme or party type under the same key cannot file the contribution under a party
    /// the key alone does not tell apart.
    /// </summary>
    /// <remarks>
    /// Invariant: when it is set, <see cref="ExpectedSubject"/> is set too and equals its <see cref="SubjectLinkIdentity.Key"/>.
    /// The store checks the invariant (a write that breaks it is a programmer error: <see cref="ArgumentException"/>,
    /// nothing applied, before any precondition), not this record, since an <c>init</c> check would depend on the order of
    /// the initializers. The link in effect before the contribution decides, exactly as for <see cref="ExpectedSubject"/>
    /// (for a <see cref="NewEhr"/>, the EHR_STATUS it is created with), read as <see cref="SubjectLinkIdentity.TryFromEhrStatus"/>
    /// reads it, and it is checked at the same point of the order (after <see cref="CommitResult.EhrNotFound"/> and
    /// <see cref="CommitResult.EhrAlreadyExists"/>, before every other precondition): when any of the four parts differs
    /// (ordinal), or the EHR has no link of that shape, the commit returns <see cref="CommitResult.SubjectLinkMismatch"/>
    /// and applies nothing, the ingestion write included. Only a store whose unit of work declares
    /// <see cref="IEnforcesSubjectLinkIdentity"/> (it subscribes to the DataLayer test support's
    /// <c>SubjectLinkIdentityPreconditionContractTests</c>) may be given it: a store that compares the key alone would pass
    /// such a change, so the application refuses the operations that rely on it with any other store.
    /// </remarks>
    public SubjectLinkIdentity? ExpectedSubjectLink { get; init; }

    private static void ValidateNewEhr(Guid ehrId, IReadOnlyList<VersionWrite> versions, NewEhrWrite? newEhr)
    {
        if (newEhr is not null && newEhr.EhrId != ehrId)
        {
            throw new ArgumentException("The new EHR must have the contribution's EHR id.", nameof(newEhr));
        }

        int statusCreates = versions.Count(
            v => v.Kind == VersionedObjectKind.EhrStatus && v.Operation == VersionOperation.Create);
        int expected = newEhr is null ? 0 : 1;
        if (statusCreates != expected)
        {
            throw new ArgumentException(
                "An EHR_STATUS is created exactly once, together with its EHR: a new EHR needs one EHR_STATUS create and an existing EHR none.",
                nameof(versions));
        }
    }
}
