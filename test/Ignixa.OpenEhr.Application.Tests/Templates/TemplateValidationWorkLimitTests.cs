// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// F54: the template check's work is bounded per COMPOSITION and per command, a direct POST or PUT or a whole
/// contribution sharing one budget. Exhausting either is the validator's <c>unsupported-constraint</c> finding, so the
/// command is <see cref="OpenEhrProblem.Unprocessable"/> and nothing is committed. Cancellation reaches the validator,
/// and findings past the validator's diagnostic text limit end in a fixed <c>diagnostic-limit</c> finding at <c>/</c>.
/// </summary>
public sealed class TemplateValidationWorkLimitTests
{
    private const string WorkLimit = "The composition exceeds the server's template validation work limit. (unsupported-constraint)";
    private const string WrongCategory = "/category/defining_code: The terminology or code is not permitted. (code-phrase)";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;

    // The work units one test COMPOSITION costs to validate against its template, measured rather than assumed, so the
    // limits below stay exact if the validator's cost model changes.
    private static readonly int CompositionCost = WorkUnitsToValidate(OpenEhrTestRm.Composition());

    [Fact]
    public async Task GivenContributionWhoseCompositionsTogetherExceedTheCommandBudget_WhenCommitting_ThenTheLaterVersionIsUnprocessableAndNothingIsCommitted()
    {
        var app = new ApplicationHarness(options =>
        {
            options.TemplateValidationMaxWorkUnitsPerComposition = CompositionCost;
            options.TemplateValidationMaxWorkUnitsPerCommand = 2 * CompositionCost;
        });
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        int commits = app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitThreeCompositionsAsync(app, ehr.EhrId);

        // Each version alone fits its own limit; the third finds the command's budget spent.
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[2]: /: {WorkLimit}"]);
        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // Once a version's validation is denied a work charge, no later version can pass, so none is checked: its template is
    // never read, and neither its missing template id nor its broken content is reported.
    [Fact]
    public async Task GivenVersionThatSpendsTheCommandBudget_WhenCommittingAContribution_ThenNoLaterVersionIsCheckedOrItsTemplateRead()
    {
        const string laterTemplateId = "ignixa_after_budget.en.v1";
        var app = new ApplicationHarness(options =>
        {
            options.TemplateValidationMaxWorkUnitsPerComposition = CompositionCost;
            options.TemplateValidationMaxWorkUnitsPerCommand = 2 * CompositionCost;
        });
        (await app.UploadTemplate.HandleAsync(
            new UploadTemplateCommand(Tenant, OptText.TestTemplate(laterTemplateId, string.Empty)), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        var store = new CountingTemplateStore(app.Store);
        var handler = new CommitContributionHandler(
            app.Store, app.Store, app.Store, app.UnitOfWork, app.SystemIds, app.Options, app.Time, new TemplateCatalog(store, app.Options), app.CodeMemberships, app.DirectoryGuardrails);
        Composition later = PersistentCategory(OpenEhrTestRm.Composition("Later"));
        later.ArchetypeDetails!.TemplateId = new TemplateId { Value = laterTemplateId };
        Composition untemplated = OpenEhrTestRm.Composition("Untemplated");
        untemplated.ArchetypeDetails!.TemplateId = null;
        int commits = app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    .. Enumerable.Range(0, 3).Select(i => Created(OpenEhrTestRm.Composition(string.Create(CultureInfo.InvariantCulture, $"Composition {i}")))),
                    Created(later),
                    Created(untemplated),
                ],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[2]: /: {WorkLimit}"]);
        store.ReadsOf(laterTemplateId).ShouldBe(0);
        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionWithinTheCommandBudget_WhenCommitting_ThenEveryVersionCommits()
    {
        var app = new ApplicationHarness(options =>
        {
            options.TemplateValidationMaxWorkUnitsPerComposition = CompositionCost;
            options.TemplateValidationMaxWorkUnitsPerCommand = 3 * CompositionCost;
        });
        EhrView ehr = await app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await CommitThreeCompositionsAsync(app, ehr.EhrId);

        result.Value.Versions.Count.ShouldBe(3);
    }

    // The budget belongs to the command, not to the handler: each direct POST starts with its own.
    [Fact]
    public async Task GivenCommandBudgetForOneComposition_WhenCreatingCompositionsInSeparateCommands_ThenEachCommits()
    {
        var app = new ApplicationHarness(options => options.TemplateValidationMaxWorkUnitsPerCommand = CompositionCost);
        EhrView ehr = await app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> first = await CreateAsync(app, ehr.EhrId, OpenEhrTestRm.Composition("First"));
        OpenEhrResult<VersionView> second = await CreateAsync(app, ehr.EhrId, OpenEhrTestRm.Composition("Second"));

        first.IsSuccess.ShouldBeTrue();
        second.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenWorkBudgetExhaustedAtUnknownAttributeWithBracketedDigits_WhenCreatingComposition_ThenErrorUsesRootWithoutEchoingNameOrDigits()
    {
        const string templateId = "ignixa_unknown_attribute_budget.en.v1";
        const string marker = "content[4242424242]";
        var app = new ApplicationHarness(options => options.TemplateValidationMaxWorkUnitsPerComposition = 1);
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        string xml = OptText.TestTemplate(
            templateId,
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{marker}</rm_attribute_name>"
            + $"<existence>{OptText.Interval(0, 1)}</existence></attributes>");
        (await app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, xml), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = templateId };

        OpenEhrResult<VersionView> result = await CreateAsync(app, ehr.EhrId, composition);

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.Single();
        error.ShouldBe($"/: {WorkLimit}");
        error.ShouldNotContain(marker);
        error.ShouldNotContain("4242424242");
    }

    [Fact]
    public async Task GivenCompositionNeedingMoreWorkThanThePerCompositionLimit_WhenCreatingIt_ThenUnprocessableAndNothingIsCommitted()
    {
        CompositionCost.ShouldBeGreaterThan(1);
        var app = new ApplicationHarness(options => options.TemplateValidationMaxWorkUnitsPerComposition = CompositionCost - 1);
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        int commits = app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateAsync(app, ehr.EhrId, OpenEhrTestRm.Composition());

        // The missing unit is spent on the deepest constrained attribute, but the public work-limit path is always root.
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"/: {WorkLimit}"]);
        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionNeedingMoreWorkThanThePerCompositionLimit_WhenUpdatingIt_ThenUnprocessableAndTheLatestVersionIsUnchanged()
    {
        // The first version commits through a harness with the default limits over the same store.
        var app = new ApplicationHarness(options => options.TemplateValidationMaxWorkUnitsPerComposition = CompositionCost - 1);
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        var unlimited = new CreateCompositionHandler(
            app.Store, app.Store, app.UnitOfWork, app.SystemIds, new OpenEhrApplicationOptions(), app.Time, app.Templates, app.CodeMemberships);
        VersionView first = (await unlimited.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, OpenEhrTestRm.Composition(), AuditInput.Empty), CancellationToken.None)).Value;
        int commits = app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, OpenEhrTestRm.Composition(), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"/: {WorkLimit}"]);
        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // The token is canceled after the template is read, so only the validator can observe it; the COMPOSITION breaks
    // its template, so a validator that ignored the token would answer 422.
    [Fact]
    public async Task GivenRequestCanceledWhileItsCompositionIsValidated_WhenCreatingIt_ThenOperationCanceledRatherThanUnprocessable()
    {
        var app = new ApplicationHarness();
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        using var cancellation = new CancellationTokenSource();
        var handler = new CreateCompositionHandler(
            app.Store, app.Store, app.UnitOfWork, app.SystemIds, app.Options, app.Time,
            new TemplateCatalog(new CancelingTemplateStore(app.Store, cancellation), app.Options), app.CodeMemberships);
        int commits = app.UnitOfWork.Commits.Count;

        await Should.ThrowAsync<OperationCanceledException>(() => handler.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, PersistentCategory(OpenEhrTestRm.Composition()), AuditInput.Empty), cancellation.Token));

        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenRequestCanceledWhileItsCompositionsAreValidated_WhenCommittingAContribution_ThenOperationCanceledRatherThanUnprocessable()
    {
        var app = new ApplicationHarness();
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        using var cancellation = new CancellationTokenSource();
        var handler = new CommitContributionHandler(
            app.Store, app.Store, app.Store, app.UnitOfWork, app.SystemIds, app.Options, app.Time,
            new TemplateCatalog(new CancelingTemplateStore(app.Store, cancellation), app.Options), app.CodeMemberships, app.DirectoryGuardrails);
        int commits = app.UnitOfWork.Commits.Count;

        await Should.ThrowAsync<OperationCanceledException>(() => handler.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(PersistentCategory(OpenEhrTestRm.Composition()), null, ApplicationHarness.ChangeType("249"))],
                AuditInput.Empty),
            cancellation.Token));

        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // The token is canceled after the template lookup has returned the template and before the code after it runs: the
    // gate's continuation after the lookup is the first posted to the synchronization context (the catalog's own wait
    // never resumes on it), which holds it until then. Only the validator, which the gate calls next, can observe the
    // cancellation; the COMPOSITION breaks its template, so a validator not given the request's token would answer 422.
    [Fact]
    public async Task GivenRequestCanceledAfterItsTemplateWasLookedUp_WhenCreatingACompositionBreakingIt_ThenTheValidatorEndsItAsOperationCanceled()
    {
        TimeSpan guard = TimeSpan.FromSeconds(30);
        var app = new ApplicationHarness();
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        var store = new CountingTemplateStore(app.Store);
        var readReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate = readReleased.Task;
        var handler = new CreateCompositionHandler(
            app.Store, app.Store, app.UnitOfWork, app.SystemIds, app.Options, app.Time, new TemplateCatalog(store, app.Options), app.CodeMemberships);
        using var cancellation = new CancellationTokenSource();
        var context = new QueueingSynchronizationContext();
        int commits = app.UnitOfWork.Commits.Count;
        Task<OpenEhrResult<VersionView>> creating = context.Run(() => handler.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, PersistentCategory(OpenEhrTestRm.Composition()), AuditInput.Empty), cancellation.Token));
        creating.IsCompleted.ShouldBeFalse();

        readReleased.SetResult();
        System.Action afterLookup = await context.NextAsync(guard);
        store.Reads.ShouldBe([(Tenant, OpenEhrTestRm.TemplateId)]);
        await cancellation.CancelAsync();
        afterLookup();
        await context.RunUntilCompletedAsync(creating, guard);

        await Should.ThrowAsync<OperationCanceledException>(() => creating);
        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // The same COMPOSITION, uncanceled, is the 422 the canceled requests above would have been without the token.
    [Fact]
    public async Task GivenCompositionBreakingItsTemplateAndNoCancellation_WhenCreatingIt_ThenUnprocessable()
    {
        var app = new ApplicationHarness();
        EhrView ehr = await app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await CreateAsync(app, ehr.EhrId, PersistentCategory(OpenEhrTestRm.Composition()));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([WrongCategory]);
    }

    // The validator charges each parser warning more text than the parser did (its "OPT line:position:" prefix and its
    // path), so a template the parser accepts with these warnings yields more finding text than the validator reports.
    // The padding in each dropped constraint's RM type is template text, never echoed.
    [Fact]
    public async Task GivenFindingsBeyondTheDiagnosticTextLimit_WhenCreatingACompositionOfTheTemplate_ThenTheyEndInTheFixedDiagnosticLimitSentenceAtTheRoot()
    {
        const string templateId = "ignixa_diagnostic_limit.en.v1";
        const int warnings = 970;
        string rmType = "DV_TEXT_" + new string('Q', 120);
        var app = new ApplicationHarness();
        EhrView ehr = await app.CreateEhrAsync(Tenant);
        string xml = OptText.TestTemplate(templateId, string.Concat(Enumerable.Range(0, warnings).Select(_ =>
            $"\n<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name><occurrences>{OptText.Interval(1, 1)}</occurrences><node_id/></children>")));
        (await app.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, xml), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = templateId };

        OpenEhrResult<VersionView> result = await CreateAsync(app, ehr.EhrId, composition);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.Count.ShouldBeInRange(2, warnings);
        errors[^1].ShouldBe("/: The findings exceed the diagnostic text limit; the remaining findings are not reported. (diagnostic-limit)");
        errors.Take(errors.Count - 1).ShouldAllBe(e => e.EndsWith(
            ": The template has a constraint outside any attribute, which is not applied. (unaddressable-children)", StringComparison.Ordinal));
        errors.ShouldAllBe(e => !e.Contains("QQQQ", StringComparison.Ordinal));
    }

    private static int WorkUnitsToValidate(Composition composition)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(OpenEhrTestRm.TemplateOptXml()));
        OperationalTemplate template = OperationalTemplateParser.Parse(stream);
        return Enumerable.Range(1, 1_000).First(units =>
            TemplateValidator.Validate(composition, template, new TemplateValidationOptions { MaxWorkUnits = units }).Count == 0);
    }

    private static Composition PersistentCategory(Composition composition)
    {
        composition.Category = ApplicationHarness.OpenEhrCoded("431", "persistent");
        return composition;
    }

    private static ContributionVersionInput Created(Composition composition) => new(composition, null, ApplicationHarness.ChangeType("249"));

    private static Task<OpenEhrResult<VersionView>> CreateAsync(ApplicationHarness app, Guid ehrId, Composition composition) =>
        app.CreateComposition.HandleAsync(new CreateCompositionCommand(Tenant, ehrId, composition, AuditInput.Empty), CancellationToken.None);

    private static Task<OpenEhrResult<ContributionView>> CommitThreeCompositionsAsync(ApplicationHarness app, Guid ehrId) =>
        app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehrId,
                [.. Enumerable.Range(0, 3).Select(i => new ContributionVersionInput(
                    OpenEhrTestRm.Composition(string.Create(CultureInfo.InvariantCulture, $"Composition {i}")), null, ApplicationHarness.ChangeType("249")))],
                AuditInput.Empty),
            CancellationToken.None);
}
