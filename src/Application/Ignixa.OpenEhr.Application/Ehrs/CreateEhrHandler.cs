// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>Handles <see cref="CreateEhrCommand"/>.</summary>
public sealed class CreateEhrHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<CreateEhrCommand, OpenEhrResult<EhrView>>
{
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);

    public async Task<OpenEhrResult<EhrView>> HandleAsync(CreateEhrCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<VersionPlan> plan = VersionPlan.NewEhrStatus(request.EhrStatus ?? EhrStatusRules.CreateDefault(), request.Audit);
        return await _committer.CreateEhrAsync(request.TenantId, _systemIds.GetSystemId(request.TenantId), Guid.NewGuid(), plan, cancellationToken);
    }
}