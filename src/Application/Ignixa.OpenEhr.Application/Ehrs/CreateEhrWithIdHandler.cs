// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>Handles <see cref="CreateEhrWithIdCommand"/>.</summary>
public sealed class CreateEhrWithIdHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<CreateEhrWithIdCommand, OpenEhrResult<EhrView>>
{
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);

    public async Task<OpenEhrResult<EhrView>> HandleAsync(CreateEhrWithIdCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A nil id is answered alone, before planning: the EHR_STATUS and audit errors are not listed with it.
        if (request.EhrId == Guid.Empty)
        {
            return new OpenEhrProblem.Invalid(["The nil UUID is not a valid EHR id."]);
        }

        OpenEhrResult<VersionPlan> plan = VersionPlan.NewEhrStatus(request.EhrStatus ?? EhrStatusRules.CreateDefault(), request.Audit);
        return await _committer.CreateEhrAsync(request.TenantId, _systemIds.GetSystemId(request.TenantId), request.EhrId, plan, cancellationToken);
    }
}