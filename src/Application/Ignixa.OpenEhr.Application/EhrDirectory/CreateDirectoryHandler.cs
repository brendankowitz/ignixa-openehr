// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// Handles <see cref="CreateDirectoryCommand"/>. The refusals come in this order, the first that applies being the answer:
/// a storage without the directory capability is <see cref="OpenEhrProblem.NotSupported"/>, before anything is read; then
/// the plan (<see cref="OpenEhrProblem.Invalid"/> for the audit, <see cref="OpenEhrProblem.Unprocessable"/> for the
/// FOLDER: its bounds, the RM rules, the directory rules); then the commit's checks: <see cref="OpenEhrProblem.EhrNotFound"/>,
/// <see cref="OpenEhrProblem.NotModifiable"/>, and the store's <see cref="OpenEhrProblem.AlreadyExists"/> when the EHR
/// already has a directory.
/// </summary>
public sealed class CreateDirectoryHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider,
    DirectoryGuardrailOptions guardrails)
    : IRequestHandler<CreateDirectoryCommand, OpenEhrResult<VersionView>>
{
    private readonly bool _supported = DirectoryCapability.ForWrites(versionedObjects, unitOfWork) is not null;
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly DirectoryGuardrailOptions _guardrails = guardrails ?? throw new ArgumentNullException(nameof(guardrails));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(CreateDirectoryCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_supported)
        {
            return new OpenEhrProblem.NotSupported(DirectoryCapability.NotSupported);
        }

        OpenEhrResult<VersionPlan> plan = VersionPlan.NewFolder(request.Folder, request.Audit, new DirectoryRules(_guardrails));
        return await _committer.CommitVersionAsync(
            request.TenantId, _systemIds.GetSystemId(request.TenantId), request.EhrId, plan, cancellationToken);
    }
}
