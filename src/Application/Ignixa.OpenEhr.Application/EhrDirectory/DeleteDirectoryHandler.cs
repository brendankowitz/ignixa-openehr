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
/// Handles <see cref="DeleteDirectoryCommand"/>. The refusals come in this order, the first that applies being the answer:
/// a storage without the directory capability is <see cref="OpenEhrProblem.NotSupported"/>, before anything is read; then
/// the plan (<see cref="OpenEhrProblem.Invalid"/> for a malformed <c>If-Match</c> or the audit); then an unknown EHR
/// (<see cref="OpenEhrProblem.EhrNotFound"/>) or one without a directory (<see cref="OpenEhrProblem.NotFound"/>); then the
/// commit's checks: <see cref="OpenEhrProblem.NotModifiable"/>, a stale <c>If-Match</c>
/// (<see cref="OpenEhrProblem.VersionConflict"/>, the committer's and the store's NotLatest answered as the conflict
/// ITS-REST names for this route), a directory already deleted and a preceding version numbered the last a version can
/// have (both <see cref="OpenEhrProblem.Invalid"/>).
/// </summary>
public sealed class DeleteDirectoryHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<DeleteDirectoryCommand, OpenEhrResult<VersionView>>
{
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly IFolderStore? _folders = DirectoryCapability.ForWrites(versionedObjects, unitOfWork);
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(DeleteDirectoryCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_folders is null)
        {
            return new OpenEhrProblem.NotSupported(DirectoryCapability.NotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.IfMatchVersionUid);
        Guid? directoryUid = await _folders.GetDirectoryUidAsync(request.TenantId, request.EhrId, cancellationToken);
        OpenEhrResult<VersionPlan> plan = VersionPlan.FolderDelete(
            directoryUid, new ObjectVersionId { Value = request.IfMatchVersionUid }, request.Audit);
        if (!plan.IsSuccess)
        {
            return plan.Problem;
        }

        if (directoryUid is null)
        {
            return await DirectoryCapability.MissingAsync(_ehrs, request.TenantId, request.EhrId, cancellationToken);
        }

        OpenEhrResult<VersionView> deleted = await _committer.CommitVersionAsync(
            request.TenantId, _systemIds.GetSystemId(request.TenantId), request.EhrId, plan, cancellationToken);
        return !deleted.IsSuccess && deleted.Problem is OpenEhrProblem.NotLatest stale
            ? new OpenEhrProblem.VersionConflict(stale.LatestVersionUid, stale.Message)
            : deleted;
    }
}
