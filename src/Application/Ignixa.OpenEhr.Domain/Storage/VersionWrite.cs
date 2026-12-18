// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// One version to commit. The shape is validated on construction: a create has no expected preceding version and
/// is trunk version 1, an update or delete names the version it follows, only a delete has no data (and exactly the
/// delete carries the <see cref="OpenEhrTerms.LifecycleDeleted"/> lifecycle state), only a composition or a FOLDER can be
/// deleted (an EHR_STATUS lives as long as its EHR), the data matches the kind, and the version uid belongs to the versioned
/// object: its object id is the versioned object's uid in the canonical lower-case <c>D</c> form, so every stored version
/// uid is spelled canonically. Both uids are trunk versions and are copied on construction and on every read, so changing the caller's
/// objects or the objects a reader gets does not affect the write. Whether the expected preceding version is still the
/// latest is decided by the store at commit time, comparing the uids ordinally, as whole strings: callers pass object ids
/// in their canonical lower-case <c>D</c> form (as the server assigns them), and an expected preceding version that
/// differs from the latest only in case (of the object id or the creating system id) is a conflict. The subject an
/// EHR_STATUS write links its EHR to is not a separate input: it is the subject the status names (see
/// <see cref="SubjectKey.TryFromEhrStatus"/>). <see cref="Data"/> is the caller's object and may still change after
/// construction, so a store derives the subject (and any other fact it checks or indexes) from the one snapshot of the
/// data it stores, never by reading <see cref="Data"/> again; the stored status and its subject link then cannot disagree.
/// The content's root <c>uid</c> must be the version uid when the write is committed (ADR 2612: the content's uid copies
/// the version uid): an OBJECT_VERSION_ID whose value equals <see cref="Uid"/>'s, ordinally. It is not checked here,
/// because callers stamp it after construction (the Application assigns every version's uid to its content once all the
/// contribution's versions are planned); the store checks it on its snapshot and throws <see cref="ArgumentException"/>
/// for a missing or different uid rather than storing or restamping the content.
/// </summary>
public sealed record VersionWrite
{
    // The validated uids are kept as text: ObjectVersionId is a mutable RM object, so handing out a stored instance
    // would let a reader change the write after validation.
    private readonly string _uid;
    private readonly string? _expectedPrecedingVersionUid;

    /// <summary>Initializes a new instance of the <see cref="VersionWrite"/> class.</summary>
    /// <param name="kind">The kind of the versioned object.</param>
    /// <param name="versionedObjectUid">
    /// The versioned object's uid; <paramref name="uid"/>'s object id must be exactly its canonical lower-case <c>D</c>
    /// form (<c>ToString("D")</c>): the hyphenless <c>N</c> form, which the RM reads as an internet id, and upper case
    /// are rejected, since stores compare uids ordinally.
    /// </param>
    /// <param name="operation">What the version does; a defined <see cref="VersionOperation"/> (not, for example, its default).</param>
    /// <param name="uid">The new version's uid, a trunk version (not a branch); it must be latest plus one (checked by the store).</param>
    /// <param name="expectedPrecedingVersionUid">The trunk version this one follows; null exactly for a create.</param>
    /// <param name="commitAudit">
    /// The version's commit audit. Its <c>time_committed</c> must name <paramref name="timeCommitted"/> when the write is
    /// committed (<see cref="AuditTimeCommitted.Matches"/>; checked by the store on its capture, not here).
    /// </param>
    /// <param name="lifecycleState">The version lifecycle state code.</param>
    /// <param name="timeCommitted">
    /// When the version is committed: a whole millisecond, as its audit's <c>time_committed</c> names it. Checked by the
    /// store at commit time, not here: not earlier than its EHR's creation and, for an update or delete, not earlier than
    /// the version it follows (equal is allowed).
    /// </param>
    /// <param name="data">
    /// The content; null exactly for a delete. An EHR_STATUS's subject external reference, when present, must have both
    /// a namespace and an id value (see <see cref="SubjectKey.TryFromEhrStatus"/>). Its root uid must be
    /// <paramref name="uid"/> by the time the write is committed (checked by the store, not here).
    /// </param>
    /// <exception cref="ArgumentException">The arguments are inconsistent.</exception>
    public VersionWrite(
        VersionedObjectKind kind,
        Guid versionedObjectUid,
        VersionOperation operation,
        ObjectVersionId uid,
        ObjectVersionId? expectedPrecedingVersionUid,
        AuditDetails commitAudit,
        string lifecycleState,
        DateTimeOffset timeCommitted,
        Locatable? data)
    {
        ArgumentNullException.ThrowIfNull(uid);
        ArgumentNullException.ThrowIfNull(commitAudit);
        ArgumentException.ThrowIfNullOrEmpty(lifecycleState);

        // Every shape rule below reads "not a create and not a delete" as an update, so an undefined value would pass as one.
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentException("The operation is not a defined VersionOperation.", nameof(operation));
        }

        // The uids are mutable RM objects: validate and keep private copies, so changing the caller's objects later
        // cannot turn a validated write into an invalid one.
        ObjectVersionId versionUid = TrunkCopy(uid, nameof(uid));
        ObjectVersionId? precedingUid = expectedPrecedingVersionUid is null
            ? null
            : TrunkCopy(expectedPrecedingVersionUid, nameof(expectedPrecedingVersionUid));
        ValidateOperationShape(operation, versionUid, precedingUid, lifecycleState, data);
        ValidateKind(kind, operation, data);

        // Ordinal, not Guid equality: Guid parsing also accepts the hyphenless N form (an internet id to the RM) and
        // upper case, and stores compare uids as whole strings, so only the canonical spelling may become a stored uid.
        if (!string.Equals(versionUid.ObjectIdPart, versionedObjectUid.ToString("D"), StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The version uid's object id must be the versioned object's uid in its canonical lower-case D form.",
                nameof(uid));
        }

        Kind = kind;
        VersionedObjectUid = versionedObjectUid;
        Operation = operation;
        _uid = versionUid.Value!;
        _expectedPrecedingVersionUid = precedingUid?.Value;
        CommitAudit = commitAudit;
        LifecycleState = lifecycleState;
        TimeCommitted = timeCommitted;
        Data = data;
    }

    /// <summary>Gets the kind of the versioned object.</summary>
    public VersionedObjectKind Kind { get; }

    /// <summary>Gets the versioned object's uid.</summary>
    public Guid VersionedObjectUid { get; }

    /// <summary>Gets what the version does.</summary>
    public VersionOperation Operation { get; }

    /// <summary>Gets the new version's uid; each read returns a new instance, so changing it cannot change the write.</summary>
    public ObjectVersionId Uid => ObjectVersionId.Parse(_uid);

    /// <summary>
    /// Gets the version this one follows; null exactly for a create. Each read returns a new instance, so changing it
    /// cannot change the write.
    /// </summary>
    public ObjectVersionId? ExpectedPrecedingVersionUid =>
        _expectedPrecedingVersionUid is null ? null : ObjectVersionId.Parse(_expectedPrecedingVersionUid);

    /// <summary>Gets the version's commit audit.</summary>
    public AuditDetails CommitAudit { get; }

    /// <summary>Gets the version lifecycle state code.</summary>
    public string LifecycleState { get; }

    /// <summary>Gets when the version is committed.</summary>
    public DateTimeOffset TimeCommitted { get; }

    /// <summary>
    /// Gets the content; null exactly for a delete. This is the caller's object, not a copy: a store reads it once,
    /// when it captures the version, and derives everything it checks or indexes from that capture.
    /// </summary>
    public Locatable? Data { get; }

    private static ObjectVersionId TrunkCopy(ObjectVersionId id, string paramName)
    {
        if (!ObjectVersionId.TryParse(id.Value, out ObjectVersionId? copy))
        {
            throw new ArgumentException("The version uid is not a valid OBJECT_VERSION_ID.", paramName);
        }

        return copy.IsBranch
            ? throw new ArgumentException("The version uid is a branch version; only trunk versions are stored.", paramName)
            : copy;
    }

    private static void ValidateOperationShape(
        VersionOperation operation,
        ObjectVersionId uid,
        ObjectVersionId? expectedPrecedingVersionUid,
        string lifecycleState,
        Locatable? data)
    {
        bool isCreate = operation == VersionOperation.Create;
        bool isDelete = operation == VersionOperation.Delete;
        if (isCreate == (expectedPrecedingVersionUid is not null))
        {
            throw new ArgumentException(
                "A create must have no expected preceding version, and an update or delete must have one.",
                nameof(expectedPrecedingVersionUid));
        }

        if (isCreate && uid.TrunkVersion != 1)
        {
            throw new ArgumentException(
                $"A create must be trunk version 1, not {uid.TrunkVersion.ToString(CultureInfo.InvariantCulture)}.",
                nameof(uid));
        }

        if (isDelete != (data is null))
        {
            throw new ArgumentException("Only a delete has no data.", nameof(data));
        }

        if (isDelete != (lifecycleState == OpenEhrTerms.LifecycleDeleted))
        {
            throw new ArgumentException(
                $"Only a delete has the lifecycle state '{OpenEhrTerms.LifecycleDeleted}' (deleted).", nameof(lifecycleState));
        }
    }

    private static void ValidateKind(VersionedObjectKind kind, VersionOperation operation, Locatable? data)
    {
        bool dataMatchesKind = kind switch
        {
            VersionedObjectKind.Composition => data is null or Composition,
            VersionedObjectKind.EhrStatus => data is null or EhrStatus,
            VersionedObjectKind.Folder => data is null or Folder,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown versioned object kind."),
        };
        if (!dataMatchesKind)
        {
            throw new ArgumentException($"The data is a {data!.GetType().Name}, which is not a {kind}.", nameof(data));
        }

        if (kind == VersionedObjectKind.EhrStatus && operation == VersionOperation.Delete)
        {
            throw new ArgumentException("An EHR_STATUS cannot be deleted; it lives as long as its EHR.", nameof(operation));
        }

        // A half-specified external reference is rejected rather than read as "no subject": the Application reports it
        // as invalid input, so only a caller bypassing it reaches here, and silently unlinking would hide that.
        if (data is EhrStatus status && !SubjectKey.TryFromEhrStatus(status, out _))
        {
            throw new ArgumentException(
                "The EHR_STATUS subject external reference needs both a namespace and an id value.", nameof(data));
        }
    }
}
