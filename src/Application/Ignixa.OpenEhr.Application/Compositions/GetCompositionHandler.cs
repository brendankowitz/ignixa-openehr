// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>Handles <see cref="GetCompositionQuery"/>.</summary>
public sealed class GetCompositionHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetCompositionQuery, OpenEhrResult<VersionView>>
{
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(GetCompositionQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<UidBasedTarget> id = UidBasedTarget.Parse(request.UidBasedId);
        if (!id.IsSuccess)
        {
            return id.Problem;
        }

        if (VersionedObjectReader.ValidateSelector(id.Value.VersionUid, request.VersionAtTime) is { } invalid)
        {
            return invalid;
        }

        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(request.TenantId, request.EhrId, cancellationToken);
        if (!ehr.IsSuccess)
        {
            return ehr.Problem;
        }

        if (id.Value.ObjectUid is not { } objectUid)
        {
            return new OpenEhrProblem.NotFound("The EHR has no composition with this uid.");
        }

        OpenEhrResult<VersionedObjectRecord> composition = await _reader.GetVersionedObjectAsync(
            request.TenantId, ehr.Value, VersionedObjectKind.Composition, objectUid, cancellationToken);
        return composition.IsSuccess
            ? await _reader.GetVersionAsync(
                request.TenantId, composition.Value, id.Value.VersionUid, request.VersionAtTime, cancellationToken)
            : composition.Problem;
    }

}