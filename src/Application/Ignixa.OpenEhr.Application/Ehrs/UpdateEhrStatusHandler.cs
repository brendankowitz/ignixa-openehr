// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>
/// Handles <see cref="UpdateEhrStatusCommand"/>. The EHR is read before the request is validated, so the content's
/// declared uid is checked against the EHR's actual status together with the other request errors; an unknown EHR is
/// still reported only after the request and its content are valid.
/// </summary>
public sealed class UpdateEhrStatusHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<UpdateEhrStatusCommand, OpenEhrResult<VersionView>>
{
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(UpdateEhrStatusCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // An EHR's status uid never changes, so the one read here is the one the commit targets.
        EhrRecord? ehr = await _ehrs.GetAsync(request.TenantId, request.EhrId, cancellationToken);
        OpenEhrResult<VersionPlan> plan = VersionPlan.EhrStatusUpdate(
            ehr?.EhrStatusUid, request.PrecedingVersionUid, request.EhrStatus, request.Audit);
        return await _committer.CommitVersionAsync(request.TenantId, _systemIds.GetSystemId(request.TenantId), request.EhrId, plan, cancellationToken);
    }
}