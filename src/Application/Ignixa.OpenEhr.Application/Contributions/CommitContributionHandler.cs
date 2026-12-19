// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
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
    private readonly ContributionCommit _commit = new(
        ehrs, versionedObjects, contributions, unitOfWork, systemIds, options, timeProvider, templates, codeMemberships);

    public async Task<OpenEhrResult<ContributionView>> HandleAsync(CommitContributionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Versions);
        if (request.Versions.Count == 0)
        {
            return new OpenEhrProblem.Invalid([ContributionCommit.NoVersions]);
        }

        List<string> errors = [];
        List<string> contentErrors = [];
        ResolvedAudit? audit = ContributionCommit.CheckEnvelope(request.ContributionUid, request.Audit, errors);

        // Every version is planned, and its target checked against the earlier versions', whatever errors it has.
        List<VersionPlan> plans = ContributionCommit.PlanVersions(
            [.. request.Versions.Select(version => version is null ? null : VersionPlan.ContributionVersion(version))], errors, contentErrors);
        if (ContributionCommit.Refusal(errors, contentErrors) is { } refused)
        {
            return refused;
        }

        // Each version's COMPOSITION against its provisioned template: content errors too, reported within the command's
        // finding limits (the gate labels each with its version and stops at a terminal finding), and before the
        // store-dependent checks (the contribution uid lookup included), so nothing is committed. Planning found no
        // error, so there is one plan per version, in request order, and the plan's index is its version's.
        return await _commit.CommitAsync(
            request.TenantId,
            request.EhrId,
            request.ContributionUid,
            audit!,
            _ => Task.FromResult(new OpenEhrResult<IReadOnlyList<VersionPlan>>(plans)),
            labelPlanningErrors: false,
            cancellationToken);
    }
}
