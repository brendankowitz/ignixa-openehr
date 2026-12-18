// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// Handles <see cref="UpdateDirectoryCommand"/>. The refusals come in this order, the first that applies being the answer:
/// a storage without the directory capability is <see cref="OpenEhrProblem.NotSupported"/>, before anything is read; then
/// the plan, made with the EHR's directory read first so the content's uid is checked against it
/// (<see cref="OpenEhrProblem.Invalid"/> for a malformed <c>If-Match</c>, the audit, or a content uid naming another
/// object; <see cref="OpenEhrProblem.Unprocessable"/> for the FOLDER); then an unknown EHR
/// (<see cref="OpenEhrProblem.EhrNotFound"/>) or one without a directory (<see cref="OpenEhrProblem.NotFound"/>); then the
/// commit's checks: <see cref="OpenEhrProblem.NotModifiable"/>, a stale <c>If-Match</c>
/// (<see cref="OpenEhrProblem.VersionConflict"/>), and a preceding version numbered the last a version can have
/// (<see cref="OpenEhrProblem.Invalid"/>).
/// </summary>
public sealed class UpdateDirectoryHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider,
    DirectoryGuardrailOptions guardrails)
    : IRequestHandler<UpdateDirectoryCommand, OpenEhrResult<VersionView>>
{
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly IFolderStore? _folders = DirectoryCapability.ForWrites(versionedObjects, unitOfWork);
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly DirectoryGuardrailOptions _guardrails = guardrails ?? throw new ArgumentNullException(nameof(guardrails));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(UpdateDirectoryCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_folders is null)
        {
            return new OpenEhrProblem.NotSupported(DirectoryCapability.NotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.IfMatchVersionUid);

        // The link never changes once set; only a physical delete of the EHR removes it, with the EHR, so the directory read here
        // is the one the commit targets.
        Guid? directoryUid = await _folders.GetDirectoryUidAsync(request.TenantId, request.EhrId, cancellationToken);
        OpenEhrResult<VersionPlan> plan = VersionPlan.FolderUpdate(
            directoryUid,
            new ObjectVersionId { Value = request.IfMatchVersionUid },
            request.Folder,
            request.Audit,
            new DirectoryRules(_guardrails));
        if (!plan.IsSuccess)
        {
            return plan.Problem;
        }

        if (directoryUid is null)
        {
            return await DirectoryCapability.MissingAsync(_ehrs, request.TenantId, request.EhrId, cancellationToken);
        }

        return await _committer.CommitVersionAsync(
            request.TenantId, _systemIds.GetSystemId(request.TenantId), request.EhrId, plan, cancellationToken);
    }
}
