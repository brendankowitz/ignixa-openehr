// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// The attempt preparation of <see cref="TemplateCheckedCommit"/>: each attempt prepares its plans with its own pinned
/// templates, and the template check validates against exactly those, so a template published between the preparation
/// and the check is never mixed into the attempt.
/// </summary>
public sealed class TemplateCheckedCommitTests
{
    private const string TemplateId = "ignixa_attempt.en.v1";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string Conforming = Original + "\n<!-- revised -->";

    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenATemplatePublishedBetweenThePreparationAndTheCheck_WhenCommitting_ThenTheCheckUsesThePinnedRevisionAndTheRetryPinsTheNewOne()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        List<TemplatePins> attempts = [];

        OpenEhrResult<CommittedContribution> result = await CommitAsync(ehr, recorded, async pins =>
        {
            attempts.Add(pins);
            (await pins.GetAsync(TemplateId, CancellationToken.None)).Template.ShouldNotBeNull();
            if (attempts.Count == 1)
            {
                // The replacement publishes the new parse in the catalog: a check that looked the template up again would
                // validate against it, and state it, though the plans were prepared with the pinned one.
                (await ReplaceHandler().HandleAsync(new ReplaceTemplateCommand(Tenant, TemplateId, Conforming), CancellationToken.None))
                    .IsSuccess.ShouldBeTrue();
            }

            return Plans();
        });

        result.IsSuccess.ShouldBeTrue();
        attempts.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        attempts[0].ShouldNotBeSameAs(attempts[1]);
        recorded.Commits.Select(c => c.ExpectedTemplates![TemplateId])
            .ShouldBe([TemplateRevision.Of(Original), TemplateRevision.Of(Conforming)]);
    }

    [Fact]
    public async Task GivenAPreparationThatRefuses_WhenCommitting_ThenItsProblemIsTheAnswerAndNothingIsChecked()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        var refusal = new OpenEhrProblem.Invalid(["refused"]);

        OpenEhrResult<CommittedContribution> result = await CommitAsync(ehr, recorded, _ => Task.FromResult<OpenEhrResult<IReadOnlyList<VersionPlan>>>(refusal));

        result.Problem.ShouldBeSameAs(refusal);
        recorded.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateReplacedBeforeTheFirstCommit_WhenCommitting_ThenTheRetryPreparesAgainAndRefusesWhatTheSecondPreparationRefuses()
    {
        EhrView ehr = await ProvisionAsync();
        var recorded = new RecordingUnitOfWork(_app.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
            (await _app.Store.ReplaceAsync(Tenant, Record(Conforming), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>()));
        var refusal = new OpenEhrProblem.Unprocessable(["second"]);
        int preparations = 0;

        OpenEhrResult<CommittedContribution> result = await CommitAsync(ehr, racing, async pins =>
        {
            (await pins.GetAsync(TemplateId, CancellationToken.None)).Template.ShouldNotBeNull();
            return ++preparations == 1 ? Plans() : refusal;
        });

        result.Problem.ShouldBeSameAs(refusal);
        recorded.Commits.Count.ShouldBe(1);
    }

    private static OpenEhrResult<IReadOnlyList<VersionPlan>> Plans() =>
        new([VersionPlan.NewComposition(OpenEhrTestRm.Composition(templateId: TemplateId), AuditInput.Empty).Value]);

    private static TemplateRecord Record(string optXml) =>
        new(TemplateId, optXml, "Test", OpenEhrTestRm.CompositionArchetypeId, new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));

    private static Func<Task> Once(Func<Task> action)
    {
        bool done = false;
        return async () =>
        {
            if (!done)
            {
                done = true;
                await action();
            }
        };
    }

    private Task<OpenEhrResult<CommittedContribution>> CommitAsync(
        EhrView ehr, IOpenEhrUnitOfWork unitOfWork, Func<TemplatePins, Task<OpenEhrResult<IReadOnlyList<VersionPlan>>>> prepare)
    {
        string systemId = _app.SystemIds.GetSystemId(Tenant);
        var committer = new ContributionCommitter(_app.Store, _app.Store, unitOfWork, _app.Options, _app.Time);
        return new TemplateCheckedCommit(_app.Templates, _app.CodeMemberships, _app.Options).CommitAsync(
            Tenant,
            systemId,
            prepare,
            label: null,
            beforeCommit: null,
            (plans, revisions) => committer.AttemptAsync(
                Tenant, systemId, ehr.EhrId, null, plans[0].Audit.Audit, plans, revisions, CancellationToken.None),
            afterRefusedCommit: null,
            CancellationToken.None);
    }

    private async Task<EhrView> ProvisionAsync()
    {
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, Original), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        return await _app.CreateEhrAsync(Tenant);
    }

    private ReplaceTemplateHandler ReplaceHandler() => new(_app.Store, _app.UnitOfWork, _app.Time, _app.Templates, _app.Options);
}
