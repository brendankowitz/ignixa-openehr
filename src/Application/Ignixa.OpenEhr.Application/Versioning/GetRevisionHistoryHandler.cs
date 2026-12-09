// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>Handles <see cref="GetRevisionHistoryQuery"/>.</summary>
public sealed class GetRevisionHistoryHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetRevisionHistoryQuery, OpenEhrResult<RevisionHistory>>
{
    private readonly IVersionedObjectStore _versionedObjects = versionedObjects ?? throw new ArgumentNullException(nameof(versionedObjects));
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<RevisionHistory>> HandleAsync(GetRevisionHistoryQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (VersionedObjectReader.ValidateTarget(request.Kind, request.Uid) is { } invalid)
        {
            return invalid;
        }

        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(request.TenantId, request.EhrId, cancellationToken);
        if (!ehr.IsSuccess)
        {
            return ehr.Problem;
        }

        OpenEhrResult<VersionedObjectRecord> target = await _reader.GetVersionedObjectAsync(
            request.TenantId, ehr.Value, request.Kind, request.Uid, cancellationToken);
        if (!target.IsSuccess)
        {
            return target.Problem;
        }

        IReadOnlyList<VersionRecord> versions = await _versionedObjects.GetVersionsAsync(
            request.TenantId, target.Value.EhrId, target.Value.Uid, cancellationToken);
        if (versions.Count == 0)
        {
            throw new InvalidOperationException(
                $"Versioned object '{target.Value.Uid:D}' of EHR '{target.Value.EhrId:D}' has no versions; the store is inconsistent.");
        }

        return new RevisionHistory
        {
            Items = [.. versions.Select(v => new RevisionHistoryItem { VersionId = v.Uid, Audits = [v.CommitAudit] })],
        };
    }
}