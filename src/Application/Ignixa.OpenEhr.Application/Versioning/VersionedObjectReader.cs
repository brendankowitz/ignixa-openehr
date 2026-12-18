// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The reads shared by the handlers: an EHR, its EHR_STATUS, a versioned object of the EHR and one of its versions.
/// Every read is scoped to the request's tenant and EHR, as the ports are; something of another EHR or tenant is "not
/// found". Problem messages name what is missing or malformed, never the uid or time the request gave.
/// </summary>
internal sealed class VersionedObjectReader
{
    private readonly IEhrStore _ehrs;
    private readonly IVersionedObjectStore _versionedObjects;

    public VersionedObjectReader(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    {
        ArgumentNullException.ThrowIfNull(ehrs);
        ArgumentNullException.ThrowIfNull(versionedObjects);
        _ehrs = ehrs;
        _versionedObjects = versionedObjects;
    }

    /// <summary>Rejects a version selector that names both a version and a time, or a malformed version uid.</summary>
    public static OpenEhrProblem? ValidateSelector(ObjectVersionId? versionUid, DateTimeOffset? atTime)
    {
        if (versionUid is not null && atTime is not null)
        {
            return new OpenEhrProblem.Invalid(["Give either a version uid or a time, not both."]);
        }

        return versionUid is not null && !ObjectVersionId.TryParse(versionUid.Value, out _)
            ? new OpenEhrProblem.Invalid(["version_uid is not a valid OBJECT_VERSION_ID."])
            : null;
    }

    /// <summary>
    /// Rejects a versioned object reference that cannot name anything: every kind but the EHR_STATUS (the EHR's own when
    /// no uid is given) needs its uid.
    /// </summary>
    public static OpenEhrProblem? ValidateTarget(VersionedObjectKind kind, Guid? uid) =>
        kind != VersionedObjectKind.EhrStatus && uid is null
            ? new OpenEhrProblem.Invalid([$"A versioned {Describe(kind)} is identified by its uid."])
            : null;

    public static string Describe(VersionedObjectKind kind) => kind switch
    {
        VersionedObjectKind.Composition => "composition",
        VersionedObjectKind.EhrStatus => "EHR_STATUS",
        VersionedObjectKind.Folder => "directory",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown versioned object kind."),
    };

    public async Task<OpenEhrResult<EhrRecord>> GetEhrAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken)
    {
        EhrRecord? ehr = await _ehrs.GetAsync(tenantId, ehrId, cancellationToken);
        return ehr is null ? new OpenEhrProblem.EhrNotFound(ehrId) : ehr;
    }

    /// <summary>Gets the latest EHR_STATUS version of an existing EHR.</summary>
    /// <exception cref="InvalidOperationException">The store has no status for the EHR, which every EHR has.</exception>
    public async Task<VersionRecord> GetLatestStatusAsync(TenantId tenantId, EhrRecord ehr, CancellationToken cancellationToken)
    {
        VersionRecord? status = await _versionedObjects
            .GetLatestVersionAsync(tenantId, ehr.EhrId, ehr.EhrStatusUid, cancellationToken);
        return status is { Data: EhrStatus }
            ? status
            : throw new InvalidOperationException(
                $"EHR '{ehr.EhrId:D}' has no EHR_STATUS '{ehr.EhrStatusUid:D}' in tenant {tenantId}; the store is inconsistent.");
    }

    public async Task<EhrView> GetEhrViewAsync(TenantId tenantId, EhrRecord ehr, CancellationToken cancellationToken)
    {
        VersionRecord status = await GetLatestStatusAsync(tenantId, ehr, cancellationToken);
        return new EhrView(ehr.EhrId, ehr.SystemId, ehr.TimeCreated, VersionView.From(status));
    }

    /// <summary>
    /// Gets the EHR's versioned object of <paramref name="kind"/> with <paramref name="uid"/>; for an EHR_STATUS a null
    /// uid means the EHR's own. Call <see cref="ValidateTarget"/> first.
    /// </summary>
    public async Task<OpenEhrResult<VersionedObjectRecord>> GetVersionedObjectAsync(
        TenantId tenantId, EhrRecord ehr, VersionedObjectKind kind, Guid? uid, CancellationToken cancellationToken)
    {
        Guid target = uid ?? (kind == VersionedObjectKind.EhrStatus
            ? ehr.EhrStatusUid
            : throw new ArgumentException("Only an EHR_STATUS target can be named without its uid.", nameof(uid)));
        VersionedObjectRecord? record = await _versionedObjects
            .GetVersionedObjectAsync(tenantId, ehr.EhrId, target, cancellationToken);
        return record is not null && record.Kind == kind
            ? record
            : new OpenEhrProblem.NotFound($"The EHR has no {Describe(kind)} with this uid.");
    }

    /// <summary>
    /// Gets the version of <paramref name="target"/> with <paramref name="versionUid"/>, the one current at
    /// <paramref name="atTime"/>, or the latest. Call <see cref="ValidateSelector"/> first.
    /// </summary>
    public async Task<OpenEhrResult<VersionView>> GetVersionAsync(
        TenantId tenantId,
        VersionedObjectRecord target,
        ObjectVersionId? versionUid,
        DateTimeOffset? atTime,
        CancellationToken cancellationToken)
    {
        if (versionUid is not null)
        {
            return await GetExactVersionAsync(tenantId, target, versionUid, cancellationToken);
        }

        if (atTime is { } time)
        {
            VersionRecord? atVersion = await _versionedObjects
                .GetVersionAtTimeAsync(tenantId, target.EhrId, target.Uid, time, cancellationToken);
            return atVersion is null
                ? new OpenEhrProblem.NotFound($"The {Describe(target.Kind)} has no version at the given time.")
                : VersionView.From(atVersion);
        }

        VersionRecord latest = await _versionedObjects
            .GetLatestVersionAsync(tenantId, target.EhrId, target.Uid, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Versioned object '{target.Uid:D}' of EHR '{target.EhrId:D}' has no versions; the store is inconsistent.");
        return VersionView.From(latest);
    }

    // Only trunk versions of GUID objects exist here; the uid is looked up in its canonical form (see CanonicalVersionUid).
    private async Task<OpenEhrResult<VersionView>> GetExactVersionAsync(
        TenantId tenantId, VersionedObjectRecord target, ObjectVersionId versionUid, CancellationToken cancellationToken)
    {
        var notFound = new OpenEhrProblem.NotFound($"The {Describe(target.Kind)} has no version with this uid.");
        if (versionUid.IsBranch || !UuidText.TryParse(versionUid.ObjectIdPart, out Guid objectUid) || objectUid != target.Uid)
        {
            return notFound;
        }

        VersionRecord? version = await _versionedObjects
            .GetVersionAsync(tenantId, target.EhrId, CanonicalVersionUid.Of(objectUid, versionUid), cancellationToken);
        return version is null ? notFound : VersionView.From(version);
    }
}