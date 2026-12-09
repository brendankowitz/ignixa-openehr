// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>Handles <see cref="GetVersionQuery"/>.</summary>
public sealed class GetVersionHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetVersionQuery, OpenEhrResult<VersionView>>
{
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(GetVersionQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((VersionedObjectReader.ValidateTarget(request.Kind, request.Uid)
            ?? VersionedObjectReader.ValidateSelector(request.VersionUid, request.AtTime)) is { } invalid)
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
        return target.IsSuccess
            ? await _reader.GetVersionAsync(request.TenantId, target.Value, request.VersionUid, request.AtTime, cancellationToken)
            : target.Problem;
    }
}