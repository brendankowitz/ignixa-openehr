// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>Handles <see cref="GetContributionQuery"/>.</summary>
public sealed class GetContributionHandler(IEhrStore ehrs, IContributionStore contributions, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetContributionQuery, OpenEhrResult<ContributionView>>
{
    private readonly IContributionStore _contributions = contributions ?? throw new ArgumentNullException(nameof(contributions));
    private readonly IVersionedObjectStore _versionedObjects = versionedObjects ?? throw new ArgumentNullException(nameof(versionedObjects));
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<ContributionView>> HandleAsync(GetContributionQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(request.TenantId, request.EhrId, cancellationToken);
        if (!ehr.IsSuccess)
        {
            return ehr.Problem;
        }

        ContributionRecord? contribution = await _contributions.GetAsync(
            request.TenantId, request.EhrId, request.ContributionUid, cancellationToken);
        if (contribution is null)
        {
            return new OpenEhrProblem.NotFound($"EHR '{request.EhrId:D}' has no contribution '{request.ContributionUid:D}'.");
        }

        List<ContributionVersionRef> versions = new(contribution.Versions.Count);
        foreach (ObjectVersionId uid in contribution.Versions)
        {
            versions.Add(new ContributionVersionRef(uid, await GetKindAsync(request.TenantId, contribution, uid, cancellationToken)));
        }

        return new ContributionView(contribution.Uid, contribution.EhrId, contribution.Audit, versions);
    }

    // The contribution record holds only version uids; the kind (for the OBJECT_REF type) comes from the version itself.
    private async Task<VersionedObjectKind> GetKindAsync(
        TenantId tenantId, ContributionRecord contribution, ObjectVersionId uid, CancellationToken cancellationToken)
    {
        VersionRecord version = await _versionedObjects.GetVersionAsync(tenantId, contribution.EhrId, uid, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Contribution '{contribution.Uid:D}' lists version '{uid}', which EHR '{contribution.EhrId:D}' does not have; the store is inconsistent.");
        return version.Kind;
    }
}