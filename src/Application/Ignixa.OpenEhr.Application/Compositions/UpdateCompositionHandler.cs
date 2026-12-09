// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>Handles <see cref="UpdateCompositionCommand"/>.</summary>
public sealed class UpdateCompositionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<UpdateCompositionCommand, OpenEhrResult<VersionView>>
{
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, systemIds, options, timeProvider);

    public Task<OpenEhrResult<VersionView>> HandleAsync(UpdateCompositionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<VersionPlan> plan = VersionPlan.CompositionUpdate(
            request.VersionedObjectUid, request.PrecedingVersionUid, request.Composition, request.Audit);
        return _committer.CommitVersionAsync(request.TenantId, request.EhrId, plan, cancellationToken);
    }
}