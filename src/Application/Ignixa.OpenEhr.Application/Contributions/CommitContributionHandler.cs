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
/// errors are reported together, each version's prefixed with its <c>versions[i]</c>): any request error makes the
/// command <see cref="OpenEhrProblem.Invalid"/>, listing the request errors and then any content errors; content errors
/// alone make it <see cref="OpenEhrProblem.Unprocessable"/>. Then the versions are committed in one unit of work. A
/// client contribution uid already
/// used in the tenant is answered before every state-dependent precondition, and again if the commit fails for any of
/// them (a replay racing the command it replays), so a replayed command is <see cref="OpenEhrProblem.AlreadyExists"/>
/// rather than a conflict with the versions, or the EHR lock, it committed itself. The unit of work's own uid check
/// stays authoritative for every other race. A version whose preceding version is stale is
/// <see cref="OpenEhrProblem.VersionConflict"/> (update) or <see cref="OpenEhrProblem.NotLatest"/> (delete); the Api
/// answers both 409 here, never 412, since a contribution POST carries no <c>If-Match</c> (see
/// <see cref="OpenEhrProblem"/>).
/// </summary>
public sealed class CommitContributionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IContributionStore contributions,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider)
    : IRequestHandler<CommitContributionCommand, OpenEhrResult<ContributionView>>
{
    private readonly IContributionStore _contributions = contributions ?? throw new ArgumentNullException(nameof(contributions));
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
        List<string> contentErrors = [];
        if (request.ContributionUid == Guid.Empty)
        {
            errors.Add("The nil UUID is not a valid contribution uid.");
        }

        OpenEhrResult<ResolvedAudit> audit = CommitAudits.ForContribution(request.Audit);
        AddErrors(errors, contentErrors, "audit", audit.IsSuccess ? null : audit.Problem);
        List<VersionPlan> plans = PlanVersions(request.Versions, errors, contentErrors);
        if (errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid([.. errors, .. contentErrors]);
        }

        if (contentErrors.Count > 0)
        {
            return new OpenEhrProblem.Unprocessable(contentErrors);
        }

        // Contribution uids are unique per tenant, so the lookup is tenant-wide: a uid already used in another EHR is
        // AlreadyExists too, whatever state this command's versions are in.
        if (request.ContributionUid is { } contributionUid
            && await _contributions.ExistsAsync(request.TenantId, contributionUid, cancellationToken))
        {
            return AlreadyExists();
        }

        OpenEhrResult<CommittedContribution> committed = await _committer.CommitAsync(
            request.TenantId, request.EhrId, request.ContributionUid, audit.Value, plans, cancellationToken);

        // The committer checks the EHR, its modifiability and the versions before the store sees the uid, so a replay
        // that lost the race to the command it replays (committed after the lookup above) finds the state already moved
        // on: its versions superseded, or the EHR locked by the very contribution it replays. The uid check precedes
        // every state-dependent precondition, so whichever failure the commit reports, if the uid exists now the
        // command is answered as the replay it is.
        if (request.ContributionUid is { } uid
            && !committed.IsSuccess
            && await _contributions.ExistsAsync(request.TenantId, uid, cancellationToken))
        {
            return AlreadyExists();
        }

        return committed.Map(c => ContributionView.From(c.Record));
    }

    private static OpenEhrProblem.AlreadyExists AlreadyExists() => new(ContributionCommitter.ContributionUidInUse);

    private static List<VersionPlan> PlanVersions(
        IReadOnlyList<ContributionVersionInput> versions, List<string> errors, List<string> contentErrors)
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
                AddErrors(errors, contentErrors, label, plan.Problem);
                continue;
            }

            if (plan.Value.TargetUid is { } target && !firstIndexByTarget.TryAdd(target, i))
            {
                errors.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{label}: its versioned object is already changed by versions[{firstIndexByTarget[target]}]; a contribution holds one version per object."));
                continue;
            }

            plans.Add(plan.Value);
        }

        return plans;
    }

    // Planning reports only invalid input (Invalid) or unacceptable content (Unprocessable).
    private static void AddErrors(List<string> errors, List<string> contentErrors, string label, OpenEhrProblem? problem)
    {
        switch (problem)
        {
            case null:
                break;
            case OpenEhrProblem.Invalid invalid:
                errors.AddRange(invalid.Errors.Select(e => $"{label}: {e}"));
                break;
            case OpenEhrProblem.Unprocessable unprocessable:
                contentErrors.AddRange(unprocessable.Errors.Select(e => $"{label}: {e}"));
                break;
            default:
                throw new InvalidOperationException($"Planning reported an unexpected problem '{problem.GetType().Name}'.");
        }
    }
}