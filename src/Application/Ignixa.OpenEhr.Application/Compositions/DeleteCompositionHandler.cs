// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>Handles <see cref="DeleteCompositionCommand"/>.</summary>
public sealed class DeleteCompositionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<DeleteCompositionCommand, OpenEhrResult<VersionView>>
{
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);

    public Task<OpenEhrResult<VersionView>> HandleAsync(DeleteCompositionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<VersionPlan> plan = VersionPlan.CompositionDelete(request.PrecedingVersionUid, request.Audit);
        return _committer.CommitVersionAsync(request.TenantId, _systemIds.GetSystemId(request.TenantId), request.EhrId, plan, cancellationToken);
    }
}