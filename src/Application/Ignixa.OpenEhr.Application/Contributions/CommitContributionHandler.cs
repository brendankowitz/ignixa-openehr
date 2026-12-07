// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// Handles <see cref="CommitContributionCommand"/>: every version and the contribution audit are validated first (all
/// errors are reported together), then the versions are committed in one unit of work.
/// </summary>
public sealed class CommitContributionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<CommitContributionCommand, OpenEhrResult<ContributionView>>
{
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, systemIds, options, timeProvider);

    public async Task<OpenEhrResult<ContributionView>> HandleAsync(CommitContributionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Versions);
        if (request.Versions.Count == 0)
        {
            return new OpenEhrProblem.Invalid(["A contribution needs at least one version."]);
        }

        List<string> errors = [];
        if (request.ContributionUid == Guid.Empty)
        {
            errors.Add("The nil UUID is not a valid contribution uid.");
        }

        OpenEhrResult<ResolvedAudit> audit = CommitAudits.ForContribution(request.Audit);
        AddErrors(errors, "audit", audit.IsSuccess ? null : audit.Problem);
        List<VersionPlan> plans = PlanVersions(request.Versions, errors);
        if (errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid(errors);
        }

        OpenEhrResult<CommittedContribution> committed = await _committer.CommitAsync(
            request.TenantId, request.EhrId, request.ContributionUid, audit.Value, plans, cancellationToken);
        return committed.Map(c => ContributionView.From(c.Record));
    }

    private static List<VersionPlan> PlanVersions(IReadOnlyList<ContributionVersionInput> versions, List<string> errors)
    {
        List<VersionPlan> plans = new(versions.Count);
        Dictionary<Guid, int> firstIndexByTarget = [];
        for (int i = 0; i < versions.Count; i++)
        {
            string label = string.Create(CultureInfo.InvariantCulture, $"versions[{i}]");
            if (versions[i] is null)
            {
                errors.Add($"{label}: the version is missing.");
                continue;
            }

            OpenEhrResult<VersionPlan> plan = VersionPlan.ContributionVersion(versions[i]);
            if (!plan.IsSuccess)
            {
                AddErrors(errors, label, plan.Problem);
                continue;
            }

            if (plan.Value.TargetUid is { } target && !firstIndexByTarget.TryAdd(target, i))
            {
                errors.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{label}: versioned object '{target:D}' is already changed by versions[{firstIndexByTarget[target]}]; a contribution holds one version per object."));
                continue;
            }

            plans.Add(plan.Value);
        }

        return plans;
    }

    // Planning reports only invalid input.
    private static void AddErrors(List<string> errors, string label, OpenEhrProblem? problem)
    {
        if (problem is not null)
        {
            errors.AddRange(((OpenEhrProblem.Invalid)problem).Errors.Select(e => $"{label}: {e}"));
        }
    }
}