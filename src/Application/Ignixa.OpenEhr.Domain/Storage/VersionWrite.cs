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
/// delete carries the <see cref="OpenEhrTerms.LifecycleDeleted"/> lifecycle state), only a composition can be deleted
/// (an EHR_STATUS lives as long as its EHR), the data matches the kind, and the version uid belongs to the versioned
/// object. Both uids are trunk versions and are copied on construction and on every read, so changing the caller's
/// objects or the objects a reader gets does not affect the write. Whether the expected preceding version is still the
/// latest is decided by the store at commit time, comparing the uids ordinally, as whole strings: callers pass object ids
/// in their canonical lower-case <c>D</c> form (as the server assigns them), and an expected preceding version that
/// differs from the latest only in case (of the object id or the creating system id) is a conflict. The subject an
/// EHR_STATUS write links its EHR to is not a separate input: it is read from the status itself (see
/// <see cref="Subject"/>), so a store can never index a subject other than the one the stored status names.
/// </summary>
public sealed record VersionWrite
{
    // The validated uids are kept as text: ObjectVersionId is a mutable RM object, so handing out a stored instance
    // would let a reader change the write after validation.
    private readonly string _uid;
    private readonly string? _expectedPrecedingVersionUid;

    /// <summary>Initializes a new instance of the <see cref="VersionWrite"/> class.</summary>
    /// <param name="kind">The kind of the versioned object.</param>
    /// <param name="versionedObjectUid">The versioned object's uid; it must be the object id part of <paramref name="uid"/>.</param>
    /// <param name="operation">What the version does.</param>
    /// <param name="uid">The new version's uid, a trunk version (not a branch); it must be latest plus one (checked by the store).</param>
    /// <param name="expectedPrecedingVersionUid">The trunk version this one follows; null exactly for a create.</param>
    /// <param name="commitAudit">The version's commit audit.</param>
    /// <param name="lifecycleState">The version lifecycle state code.</param>
    /// <param name="timeCommitted">When the version is committed.</param>
    /// <param name="data">
    /// The content; null exactly for a delete. An EHR_STATUS's subject external reference, when present, must have both
    /// a namespace and an id value (see <see cref="SubjectKey.TryFromEhrStatus"/>).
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

        // The uids are mutable RM objects: validate and keep private copies, so changing the caller's objects later
        // cannot turn a validated write into an invalid one.
        ObjectVersionId versionUid = TrunkCopy(uid, nameof(uid));
        ObjectVersionId? precedingUid = expectedPrecedingVersionUid is null
            ? null
            : TrunkCopy(expectedPrecedingVersionUid, nameof(expectedPrecedingVersionUid));
        ValidateOperationShape(operation, versionUid, precedingUid, lifecycleState, data);
        ValidateKind(kind, operation, data);
        if (!Guid.TryParse(versionUid.ObjectIdPart, out Guid uidObject) || uidObject != versionedObjectUid)
        {
            throw new ArgumentException(
                $"The version uid '{versionUid}' does not belong to versioned object '{versionedObjectUid:D}'.",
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

    /// <summary>Gets the content; null exactly for a delete.</summary>
    public Locatable? Data { get; }

    /// <summary>
    /// Gets the subject an EHR_STATUS write links its EHR to, read from <see cref="Data"/> on every access (see
    /// <see cref="SubjectKey.TryFromEhrStatus"/>): null when the status names no subject external reference (the link is
    /// removed), and always null for a composition. Being derived rather than stored, it names the subject of the data
    /// as it is when the store captures it, even if the caller changed the data after construction.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The status was changed after construction so that its external reference lacks a namespace or id value.
    /// </exception>
    public SubjectKey? Subject
    {
        get
        {
            if (Data is not EhrStatus status)
            {
                return null;
            }

            return SubjectKey.TryFromEhrStatus(status, out SubjectKey? subject)
                ? subject
                : throw new InvalidOperationException(
                    "The EHR_STATUS subject external reference was changed after the write was built and no longer has both a namespace and an id value.");
        }
    }

    private static ObjectVersionId TrunkCopy(ObjectVersionId id, string paramName)
    {
        if (!ObjectVersionId.TryParse(id.Value, out ObjectVersionId? copy))
        {
            throw new ArgumentException($"'{id.Value}' is not a valid OBJECT_VERSION_ID.", paramName);
        }

        return copy.IsBranch
            ? throw new ArgumentException($"The version uid '{copy}' is a branch version; only trunk versions are stored.", paramName)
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
