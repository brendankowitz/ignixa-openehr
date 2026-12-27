// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The template check of one command's plans and its commit, shared by the composition and contribution routes: the
/// <see cref="TemplateGate"/> validates the COMPOSITIONs (any finding is <see cref="OpenEhrProblem.Unprocessable"/> and
/// nothing is committed), then the caller's commit step runs with the revisions the check validated against, which the
/// <see cref="ContributionCommitter"/> states to a store that enforces them. When the store answers
/// <see cref="CommitResult.TemplateChanged"/> (a template was replaced or deleted after the check), the catalog's entry is
/// evicted and the whole thing runs once more, the template check included, so the COMPOSITIONs are validated against
/// the template as it is stored now: a retry whose check fails answers those findings (422), and one whose commit finds a
/// template changed again answers <see cref="OpenEhrProblem.AlreadyExists"/> with
/// <see cref="ContributionCommitter.TemplateChangedMessage"/> (409). Every other answer of the store is mapped by
/// <see cref="ContributionCommitter.Map"/>. Each attempt owns its <see cref="TemplatePins"/>: a caller whose plans depend
/// on a template (a simplified-format body is decoded with its web template) prepares them per attempt with those pins,
/// so the decode, the check and the revisions stated to the store all use one template text. Holds no state beyond its
/// dependencies.
/// </summary>
internal sealed class TemplateCheckedCommit(
    TemplateCatalog templates, ITenantCodeMembershipRegistry codeMemberships, OpenEhrApplicationOptions options)
{
    /// <summary>The most times one command is checked and committed.</summary>
    public const int MaxAttempts = 2;

    private readonly TemplateCatalog _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly TemplateGate _gate = new(templates, codeMemberships, options);
    private readonly int _maxTemplatesPerCommand = options.TemplateValidationMaxTemplatesPerCommand;

    /// <summary>
    /// Checks <paramref name="plans"/> against their templates (labelled by <paramref name="label"/>, see
    /// <see cref="TemplateGate.CheckAsync"/>) and runs <paramref name="commit"/>, the command's commit step, with the
    /// revisions the check validated against; see the summary for the retry.
    /// </summary>
    /// <param name="tenantId">The command's tenant.</param>
    /// <param name="systemId">The tenant's system id, read once for the command.</param>
    /// <param name="plans">The command's plans, in request order.</param>
    /// <param name="label">The label of each plan's findings, or null for none.</param>
    /// <param name="commit">
    /// Everything the command does after the template check: a problem, or the store's unmapped answer. It runs again on a
    /// retry, so it must not depend on having run before.
    /// </param>
    /// <param name="beforeCommit">
    /// Run after the template check and before <paramref name="commit"/>, on every attempt: a problem it returns is the
    /// command's answer as it stands, confirmed (a contribution's replay found by its uid), with no commit attempted and
    /// <paramref name="afterRefusedCommit"/> not run. Null for none.
    /// </param>
    /// <param name="afterRefusedCommit">
    /// Run when the commit step answered a problem (planning against the store, or the committer's own checks) or the
    /// store answered anything but <see cref="CommitResult.Committed"/>
    /// (after the catalog entry of a changed template was evicted): a problem it returns is the command's answer, with no
    /// retry (a contribution's replay); null
    /// lets the answer be mapped or retried as usual. Null for none. It may fail or be canceled; the eviction is already
    /// made.
    /// </param>
    /// <param name="cancellationToken">The token to cancel the command.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public Task<OpenEhrResult<CommittedContribution>> CommitAsync(
        TenantId tenantId,
        string systemId,
        IReadOnlyList<VersionPlan> plans,
        Func<int, string>? label,
        Func<Task<OpenEhrProblem?>>? beforeCommit,
        Func<IReadOnlyDictionary<string, TemplateRevision>, Task<OpenEhrResult<ContributionAttempt>>> commit,
        Func<Task<OpenEhrProblem?>>? afterRefusedCommit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(commit);
        return CommitAsync(
            tenantId,
            systemId,
            _ => Task.FromResult(new OpenEhrResult<IReadOnlyList<VersionPlan>>(plans)),
            label,
            beforeCommit,
            (_, revisions) => commit(revisions),
            afterRefusedCommit,
            cancellationToken);
    }

    /// <summary>
    /// As the overload over fixed plans, but each attempt first runs <paramref name="prepare"/> with that attempt's own
    /// <see cref="TemplatePins"/>, which returns the attempt's plans or the command's answer as it stands (no check and
    /// no commit). The template check validates the plans against exactly the templates <paramref name="prepare"/>
    /// pinned (an id it pinned is never looked up again, whatever the catalog publishes meanwhile), and
    /// <paramref name="commit"/> gets the attempt's plans with the revisions the check validated against. A retry
    /// prepares again with new pins, after the eviction and <paramref name="afterRefusedCommit"/>, so a replay answer
    /// still wins over everything the new preparation finds; the plans of the earlier attempt are not used again.
    /// </summary>
    /// <param name="prepare">
    /// Prepares one attempt's plans with its pins, in request order; run once per attempt. A problem it returns is the
    /// command's answer, with no retry.
    /// </param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<CommittedContribution>> CommitAsync(
        TenantId tenantId,
        string systemId,
        Func<TemplatePins, Task<OpenEhrResult<IReadOnlyList<VersionPlan>>>> prepare,
        Func<int, string>? label,
        Func<Task<OpenEhrProblem?>>? beforeCommit,
        Func<IReadOnlyList<VersionPlan>, IReadOnlyDictionary<string, TemplateRevision>, Task<OpenEhrResult<ContributionAttempt>>> commit,
        Func<Task<OpenEhrProblem?>>? afterRefusedCommit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prepare);
        ArgumentNullException.ThrowIfNull(commit);
        for (int attempt = 1; ; attempt++)
        {
            var pins = new TemplatePins(_templates, tenantId, _maxTemplatesPerCommand);
            OpenEhrResult<IReadOnlyList<VersionPlan>> prepared = await prepare(pins);
            if (!prepared.IsSuccess)
            {
                return prepared.Problem;
            }

            IReadOnlyList<VersionPlan> plans = prepared.Value;
            TemplateCheck check = await _gate.CheckAsync(pins, systemId, plans, label, cancellationToken);
            if (check.Findings.Count > 0)
            {
                return new OpenEhrProblem.Unprocessable(check.Findings);
            }

            if (await RunAsync(beforeCommit) is { } confirmed)
            {
                return confirmed;
            }

            OpenEhrResult<ContributionAttempt> attempted = await commit(plans, check.Revisions);
            if (!attempted.IsSuccess)
            {
                return await RunAsync(afterRefusedCommit) ?? attempted.Problem;
            }

            ContributionAttempt submitted = attempted.Value;
            if (submitted.Result is CommitResult.TemplateChanged changed)
            {
                // Evicted at once, before anything that can fail or be canceled, and on the last attempt too, so the next
                // request reads the stored template rather than this entry.
                _templates.Evict(tenantId, changed.TemplateId);
            }

            if (submitted.Result is not CommitResult.Committed && await RunAsync(afterRefusedCommit) is { } answered)
            {
                return answered;
            }

            if (submitted.Result is CommitResult.TemplateChanged && attempt < MaxAttempts)
            {
                continue;
            }

            return ContributionCommitter.Map(submitted.Result).Map(record => new CommittedContribution(record, submitted.Writes));
        }
    }

    private static async Task<OpenEhrProblem?> RunAsync(Func<Task<OpenEhrProblem?>>? step) => step is null ? null : await step();
}
