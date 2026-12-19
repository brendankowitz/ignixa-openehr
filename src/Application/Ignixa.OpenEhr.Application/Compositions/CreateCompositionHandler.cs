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
/// Handles <see cref="CreateCompositionCommand"/>: the plan, then the COMPOSITION against its provisioned template
/// (<see cref="OpenEhrProblem.Unprocessable"/> on any finding), then the commit's store checks. A template replaced or
/// deleted between the check and the commit is checked again once (<see cref="TemplateCheckedCommit"/>).
/// </summary>
public sealed class CreateCompositionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships)
    : IRequestHandler<CreateCompositionCommand, OpenEhrResult<VersionView>>
{
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);
    private readonly TemplateCheckedCommit _templateCheckedCommit = new(templates, codeMemberships, options);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(CreateCompositionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string systemId = _systemIds.GetSystemId(request.TenantId);
        OpenEhrResult<VersionPlan> planned = VersionPlan.NewComposition(request.Composition, request.Audit);
        if (!planned.IsSuccess)
        {
            return planned.Problem;
        }

        VersionPlan plan = planned.Value;
        OpenEhrResult<CommittedContribution> committed = await _templateCheckedCommit.CommitAsync(
            request.TenantId,
            systemId,
            [plan],
            label: null,
            beforeCommit: null,
            revisions => _committer.AttemptAsync(
                request.TenantId, systemId, request.EhrId, null, plan.Audit.Audit, [plan], revisions, cancellationToken),
            afterRefusedCommit: null,
            cancellationToken);
        return committed.Map(c => VersionView.From(c.Writes[0], c.Record.Uid));
    }
}