// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>Handles <see cref="GetEhrQuery"/>.</summary>
public sealed class GetEhrHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetEhrQuery, OpenEhrResult<EhrView>>
{
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<EhrView>> HandleAsync(GetEhrQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(request.TenantId, request.EhrId, cancellationToken);
        return ehr.IsSuccess ? await _reader.GetEhrViewAsync(request.TenantId, ehr.Value, cancellationToken) : ehr.Problem;
    }
}