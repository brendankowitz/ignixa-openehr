// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>Handles <see cref="UpdateEhrStatusCommand"/>.</summary>
public sealed class UpdateEhrStatusHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<UpdateEhrStatusCommand, OpenEhrResult<VersionView>>
{
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, systemIds, options, timeProvider);

    public Task<OpenEhrResult<VersionView>> HandleAsync(UpdateEhrStatusCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<VersionPlan> plan = VersionPlan.EhrStatusUpdate(request.PrecedingVersionUid, request.EhrStatus, request.Audit);
        return _committer.CommitVersionAsync(request.TenantId, request.EhrId, plan, cancellationToken);
    }
}