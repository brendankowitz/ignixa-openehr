// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// Handles <see cref="CommitContributionCommand"/> in phases, the first that fails deciding the answer. Planning needs
/// no store state (nothing is read from the store while planning) and reports the errors it detects, not necessarily
/// every error in the input: an empty contribution is rejected before the audit and uids are examined, and a version
/// with an invalid change type is not examined further for its audit or content. Otherwise the audit and every version
/// are validated together, each version's errors prefixed with its <c>versions[i]</c>. Any detected request error,
/// including two versions of one versioned object (detected even when a body is invalid), makes the command
/// <see cref="OpenEhrProblem.Invalid"/>, listing the detected request errors of the audit and of every version first and
/// then the detected content errors; otherwise content errors alone make it <see cref="OpenEhrProblem.Unprocessable"/>.
/// A plan without errors then has every version's COMPOSITION validated against the template it names, as provisioned
/// in the tenant; any finding, for any version, makes the command Unprocessable, listing the findings in version order
/// until a version's work-limit finding or the command's finding limits
/// (<see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingsPerCommand"/>,
/// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxFindingCharactersPerCommand"/>) end the check, the later
/// versions then going unchecked. Only a plan without
/// errors whose COMPOSITIONs conform goes on to the other checks that need the store, each returned alone: a request
/// error the store
/// alone can show (a stored predecessor of another kind than the content, a delete whose latest version is already a
/// deletion) therefore never accompanies a content error; when planning detected no request error, that request is
/// Unprocessable. The versions are then committed in one unit of work. A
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
    TimeProvider timeProvider,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships)
    : IRequestHandler<CommitContributionCommand, OpenEhrResult<ContributionView>>
{
    private readonly IContributionStore _contributions = contributions ?? throw new ArgumentNullException(nameof(contributions));
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly TemplateCatalog _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);
    private readonly TemplateCheckedCommit _templateCheckedCommit = new(templates, codeMemberships, options);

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
        if (!audit.IsSuccess)
        {
            // CommitAudits reports only invalid input.
            errors.AddRange(((OpenEhrProblem.Invalid)audit.Problem).Errors.Select(e => $"audit: {e}"));
        }

        List<VersionPlan> plans = PlanVersions(request.Versions, errors, contentErrors);
        if (errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid([.. errors, .. contentErrors]);
        }

        if (contentErrors.Count > 0)
        {
            return new OpenEhrProblem.Unprocessable(contentErrors);
        }

        // Each version's COMPOSITION against its provisioned template: content errors too, reported within the command's
        // finding limits (the gate labels each with its version and stops at a terminal finding), and before the
        // store-dependent checks (the contribution uid lookup included), so nothing is committed. The system id is read
        // once: the version uids the check validates are the ones the commit stores, under one audit. Planning found no
        // error, so there is one plan per version, in request order, and the plan's index is its version's. A template
        // replaced or deleted after the check is checked again once, and the steps after the check run again with it.
        string systemId = _systemIds.GetSystemId(request.TenantId);
        OpenEhrResult<CommittedContribution> committed = await _templateCheckedCommit.CommitAsync(
            request.TenantId,
            systemId,
            plans,
            Label,
            revisions => CommitCheckedAsync(request, systemId, audit.Value, plans, revisions, cancellationToken),
            cancellationToken);
        return committed.Map(c => ContributionView.From(c.Record));
    }

    private static OpenEhrProblem.AlreadyExists AlreadyExists() => new(ContributionCommitter.ContributionUidInUse);

    private static string Label(int index) => string.Create(CultureInfo.InvariantCulture, $"versions[{index}]");

    // Everything after the template check, run again when a template changed before the commit.
    private async Task<OpenEhrResult<ContributionAttempt>> CommitCheckedAsync(
        CommitContributionCommand request,
        string systemId,
        ResolvedAudit audit,
        List<VersionPlan> plans,
        IReadOnlyDictionary<string, TemplateRevision> revisions,
        CancellationToken cancellationToken)
    {
        // Contribution uids are unique per tenant, so the lookup is tenant-wide: a uid already used in another EHR is
        // AlreadyExists too, whatever state this command's versions are in.
        if (request.ContributionUid is { } contributionUid
            && await _contributions.ExistsAsync(request.TenantId, contributionUid, cancellationToken))
        {
            return AlreadyExists();
        }

        OpenEhrResult<ContributionAttempt> attempted = await _committer.AttemptAsync(
            request.TenantId, systemId, request.EhrId, request.ContributionUid, audit, plans, revisions, cancellationToken);

        // The committer checks the EHR, its modifiability and the versions before the store sees the uid, so a replay
        // that lost the race to the command it replays (committed after the lookup above) finds the state already moved
        // on: its versions superseded, or the EHR locked by the very contribution it replays. The uid check precedes
        // every state-dependent precondition, so whichever failure the commit reports (a changed template included), if
        // the uid exists now the command is answered as the replay it is.
        if (request.ContributionUid is { } uid
            && attempted is not { IsSuccess: true, Value.Result: CommitResult.Committed }
            && await _contributions.ExistsAsync(request.TenantId, uid, cancellationToken))
        {
            // The replay answer wins without a retry, but a template the store reported changed is evicted all the same, so
            // the next request reads the stored template rather than the entry this command was checked against.
            if (attempted is { IsSuccess: true, Value.Result: CommitResult.TemplateChanged changed })
            {
                _templates.Evict(request.TenantId, changed.TemplateId);
            }

            return AlreadyExists();
        }

        return attempted;
    }

    // Every version is planned, and its target checked against the earlier versions', whatever errors it has: a
    // duplicate target is a request error, so it is reported even next to content errors, and each version's request
    // errors go to the request list (listed first) and its content errors to the content list.
    private static List<VersionPlan> PlanVersions(
        IReadOnlyList<ContributionVersionInput> versions, List<string> errors, List<string> contentErrors)
    {
        List<VersionPlan> plans = new(versions.Count);
        Dictionary<Guid, int> firstIndexByTarget = [];
        for (int i = 0; i < versions.Count; i++)
        {
            string label = Label(i);
            if (versions[i] is null)
            {
                errors.Add($"{label}: the version is missing.");
                continue;
            }

            VersionPlanning planning = VersionPlan.ContributionVersion(versions[i]);
            errors.AddRange(planning.RequestErrors.Select(e => $"{label}: {e}"));
            contentErrors.AddRange(planning.ContentErrors.Select(e => $"{label}: {e}"));
            if (planning.TargetUid is { } target && !firstIndexByTarget.TryAdd(target, i))
            {
                errors.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{label}: its versioned object is already changed by versions[{firstIndexByTarget[target]}]; a contribution holds one version per object."));
            }

            if (planning.Plan is { } plan)
            {
                plans.Add(plan);
            }
        }

        return plans;
    }
}