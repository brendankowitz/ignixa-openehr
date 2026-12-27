// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// The contribution machinery the canonical and the simplified-format contribution commands share: the envelope checks
/// (a version at least, the contribution uid, the contribution audit), the planning of the versions into one plan list
/// with every version's errors labelled <c>versions[i]</c> and two versions of one object refused, and the template-checked
/// commit with the contribution uid's replay precedence (see <see cref="CommitContributionHandler"/> for the phases). Holds
/// no state beyond its dependencies.
/// </summary>
internal sealed class ContributionCommit(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IContributionStore contributions,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships)
{
    /// <summary>The <see cref="OpenEhrProblem.Invalid"/> error of a contribution without versions.</summary>
    public const string NoVersions = "A contribution needs at least one version.";

    /// <summary>The request error, after its version's label, of a version the request does not carry.</summary>
    public const string MissingVersion = "the version is missing.";

    private readonly IContributionStore _contributions = contributions ?? throw new ArgumentNullException(nameof(contributions));
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);
    private readonly TemplateCheckedCommit _templateCheckedCommit = new(templates, codeMemberships, options);

    /// <summary>Returns the label of the version at <paramref name="index"/>, which prefixes its errors.</summary>
    public static string Label(int index) => string.Create(CultureInfo.InvariantCulture, $"versions[{index}]");

    /// <summary>
    /// Checks the contribution uid (never the nil UUID) and the contribution audit, adding their request errors to
    /// <paramref name="errors"/>; returns the resolved audit, or null when the audit has errors.
    /// </summary>
    public static ResolvedAudit? CheckEnvelope(Guid? contributionUid, AuditInput audit, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (contributionUid == Guid.Empty)
        {
            errors.Add("The nil UUID is not a valid contribution uid.");
        }

        OpenEhrResult<ResolvedAudit> resolved = CommitAudits.ForContribution(audit);
        if (resolved.IsSuccess)
        {
            return resolved.Value;
        }

        // CommitAudits reports only invalid input.
        errors.AddRange(((OpenEhrProblem.Invalid)resolved.Problem).Errors.Select(e => $"audit: {e}"));
        return null;
    }

    /// <summary>
    /// Collects the plans of <paramref name="plannings"/>, one per version in request order (null for a missing version):
    /// each version's request errors go to <paramref name="errors"/> and its content errors to
    /// <paramref name="contentErrors"/>, prefixed with its label, and a version whose target an earlier version already
    /// changes is a request error, reported even next to content errors. So is a second version that
    /// <paramref name="namesDirectory"/> says carries a FOLDER, once, whatever its change type
    /// (<see cref="ContributionCommitter.OneDirectoryChangeMessage"/>): an EHR has one directory, which a contribution
    /// changes at most once. Null for a contribution whose versions cannot carry a FOLDER. Without errors there is one plan
    /// per version, so a plan's index is its version's.
    /// </summary>
    public static List<VersionPlan> PlanVersions(
        IReadOnlyList<VersionPlanning?> plannings, List<string> errors, List<string> contentErrors, Func<int, bool>? namesDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(plannings);
        List<VersionPlan> plans = new(plannings.Count);
        Dictionary<Guid, int> firstIndexByTarget = [];
        int folders = 0;
        for (int i = 0; i < plannings.Count; i++)
        {
            string label = Label(i);
            if (plannings[i] is not { } planning)
            {
                errors.Add($"{label}: {MissingVersion}");
                continue;
            }

            errors.AddRange(planning.RequestErrors.Select(e => $"{label}: {e}"));
            contentErrors.AddRange(planning.ContentErrors.Select(e => $"{label}: {e}"));
            if (planning.TargetUid is { } target && !firstIndexByTarget.TryAdd(target, i))
            {
                errors.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{label}: its versioned object is already changed by versions[{firstIndexByTarget[target]}]; a contribution holds one version per object."));
            }

            if (namesDirectory is not null && namesDirectory(i) && ++folders == 2)
            {
                errors.Add(ContributionCommitter.OneDirectoryChangeMessage);
            }

            if (planning.Plan is { } plan)
            {
                plans.Add(plan);
            }
        }

        return plans;
    }

    /// <summary>
    /// Returns the problem of the errors found so far: <see cref="OpenEhrProblem.Invalid"/> listing the request errors and
    /// then the content errors when there is a request error, <see cref="OpenEhrProblem.Unprocessable"/> listing the content
    /// errors when there are only those, and null when there are none.
    /// </summary>
    public static OpenEhrProblem? Refusal(List<string> errors, List<string> contentErrors) =>
        errors.Count > 0 ? new OpenEhrProblem.Invalid([.. errors, .. contentErrors])
        : contentErrors.Count > 0 ? new OpenEhrProblem.Unprocessable(contentErrors)
        : null;

    /// <summary>
    /// Checks and commits the plans each attempt's <paramref name="prepare"/> returns (see <see cref="TemplateCheckedCommit"/>)
    /// as one contribution to the EHR <paramref name="ehrId"/>, with the template findings labelled per version and the
    /// tenant's system id read once. A client <paramref name="contributionUid"/> already used in the tenant is
    /// <see cref="OpenEhrProblem.AlreadyExists"/> before every state-dependent precondition, and again after any refused
    /// commit, so a replay is answered as such rather than as a conflict with what it committed itself. With
    /// <paramref name="labelPlanningErrors"/>, the <see cref="OpenEhrProblem.Invalid"/> the committer's planning finds for one
    /// version (its target already deleted, for example) is labelled with that version too (see
    /// <see cref="ContributionCommitter"/>); without it those errors keep the canonical contribution's unlabelled messages.
    /// A content refusal planning finds against the store (an update that breaks a VERSIONED_COMPOSITION invariant,
    /// <see cref="VersionedCompositionRules"/>) is labelled with its version either way, as the template findings are.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<ContributionView>> CommitAsync(
        TenantId tenantId,
        Guid ehrId,
        Guid? contributionUid,
        ResolvedAudit audit,
        Func<TemplatePins, Task<OpenEhrResult<IReadOnlyList<VersionPlan>>>> prepare,
        bool labelPlanningErrors,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(prepare);

        // The system id is read once: the version uids the check validates are the ones the commit stores, under one
        // audit. A template replaced or deleted after the check is checked again once, and the steps after it run again.
        string systemId = _systemIds.GetSystemId(tenantId);
        Func<int, string>? planningLabel = labelPlanningErrors ? Label : null;
        OpenEhrResult<CommittedContribution> committed = await _templateCheckedCommit.CommitAsync(
            tenantId,
            systemId,
            prepare,
            Label,
            () => ReplayedAsync(tenantId, contributionUid, cancellationToken),
            (plans, revisions) => _committer.AttemptAsync(
                tenantId, systemId, ehrId, contributionUid, audit, plans, revisions, beforeSubmit: null, planningLabel, contentLabel: Label, cancellationToken),
            () => ReplayedAsync(tenantId, contributionUid, cancellationToken),
            cancellationToken);
        return committed.Map(c => ContributionView.From(c.Record));
    }

    // Run twice per attempt by TemplateCheckedCommit. Before the commit: contribution uids are unique per tenant, so the
    // lookup is tenant-wide, and a uid already used (in another EHR too) is the answer at once, a confirmed replay with no
    // commit attempted and no second lookup. After a commit that failed (TemplateCheckedCommit has already evicted a
    // changed template's entry): the committer checks the EHR, its modifiability and the versions before the store sees
    // the uid, so a replay that lost the race to the command it replays (committed after the first lookup) finds the
    // state already moved on: its versions superseded, or the EHR locked by the very contribution it replays. The uid
    // check precedes every state-dependent precondition, so whichever failure the commit reports (a changed template
    // included), if the uid exists now the command is answered as the replay it is, without a retry.
    private async Task<OpenEhrProblem?> ReplayedAsync(TenantId tenantId, Guid? contributionUid, CancellationToken cancellationToken) =>
        contributionUid is { } uid && await _contributions.ExistsAsync(tenantId, uid, cancellationToken)
            ? new OpenEhrProblem.AlreadyExists(ContributionCommitter.ContributionUidInUse)
            : null;
}
