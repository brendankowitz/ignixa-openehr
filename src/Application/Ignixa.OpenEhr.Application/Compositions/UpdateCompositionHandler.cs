// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Handles <see cref="UpdateCompositionCommand"/>: the plan, then the COMPOSITION against its provisioned template
/// (<see cref="OpenEhrProblem.Unprocessable"/> on any finding), then the commit's store checks.
/// </summary>
public sealed class UpdateCompositionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships)
    : IRequestHandler<UpdateCompositionCommand, OpenEhrResult<VersionView>>
{
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);
    private readonly TemplateGate _templateGate = new(templates, codeMemberships, options);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(UpdateCompositionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string systemId = _systemIds.GetSystemId(request.TenantId);
        OpenEhrResult<VersionPlan> plan = VersionPlan.CompositionUpdate(
            request.VersionedObjectUid, request.PrecedingVersionUid, request.Composition, request.Audit);
        if (plan.IsSuccess
            && await _templateGate.CheckAsync(request.TenantId, systemId, [plan.Value], label: null, cancellationToken) is { Count: > 0 } errors)
        {
            return new OpenEhrProblem.Unprocessable(errors);
        }

        return await _committer.CommitVersionAsync(request.TenantId, systemId, request.EhrId, plan, cancellationToken);
    }
}