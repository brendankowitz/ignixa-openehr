// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// Handles <see cref="GetContributionQuery"/>. The stored contribution carries the kind of every version, so no version
/// is read.
/// </summary>
public sealed class GetContributionHandler(IEhrStore ehrs, IContributionStore contributions)
    : IRequestHandler<GetContributionQuery, OpenEhrResult<ContributionView>>
{
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly IContributionStore _contributions = contributions ?? throw new ArgumentNullException(nameof(contributions));

    public async Task<OpenEhrResult<ContributionView>> HandleAsync(GetContributionQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await _ehrs.GetAsync(request.TenantId, request.EhrId, cancellationToken) is null)
        {
            return new OpenEhrProblem.EhrNotFound(request.EhrId);
        }

        ContributionRecord? contribution = await _contributions.GetAsync(
            request.TenantId, request.EhrId, request.ContributionUid, cancellationToken);
        return contribution is null
            ? new OpenEhrProblem.NotFound($"EHR '{request.EhrId:D}' has no contribution '{request.ContributionUid:D}'.")
            : ContributionView.From(contribution);
    }
}