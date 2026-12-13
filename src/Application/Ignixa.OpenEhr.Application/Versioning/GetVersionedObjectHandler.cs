// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>Handles <see cref="GetVersionedObjectQuery"/>.</summary>
public sealed class GetVersionedObjectHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetVersionedObjectQuery, OpenEhrResult<VersionedObjectView>>
{
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<VersionedObjectView>> HandleAsync(GetVersionedObjectQuery request, CancellationToken cancellationToken)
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
        return target.Map(record => new VersionedObjectView(record.Uid, record.EhrId, record.TimeCreated));
    }
}