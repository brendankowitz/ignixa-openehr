// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The template findings one command reports are bounded in number and in characters, across all its COMPOSITIONs and
/// counting a contribution version's label, however many findings each validation returns within the validator's own
/// per-COMPOSITION diagnostic limit. The finding that would exceed either limit ends the list with one fixed finding at
/// <c>/</c>; the command is <see cref="OpenEhrProblem.Unprocessable"/> and nothing is committed.
/// </summary>
public sealed class TemplateFindingLimitTests
{
    private const string FindingsLimit =
        "/: The template findings exceed the server's per-request limit; the remaining findings are not reported and the remaining versions are not checked.";

    private const string TemplateId = "ignixa_many_warnings.en.v1";
    private const int WarningsPerComposition = 200;
    private const int Versions = 10;
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;

    [Fact]
    public async Task GivenContributionWhoseVersionsHaveMoreFindingsThanTheCommandReports_WhenCommitting_ThenTheFindingsStopAtTheCountLimitAndNothingIsCommitted()
    {
        const int limit = 450;
        var app = new ApplicationHarness(options => options.TemplateValidationMaxFindingsPerCommand = limit);
        EhrView ehr = await ProvisionAsync(app);
        int commits = app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitWarningCompositionsAsync(app, ehr.EhrId);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.Count.ShouldBe(limit + 1);
        errors[^1].ShouldBe(FindingsLimit);
        errors.Take(limit).ShouldAllBe(e => e.StartsWith("versions[0]: ", StringComparison.Ordinal)
            || e.StartsWith("versions[1]: ", StringComparison.Ordinal)
            || e.StartsWith("versions[2]: ", StringComparison.Ordinal));
        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionWhoseVersionsHaveMoreFindingTextThanTheCommandReports_WhenCommitting_ThenTheFindingsStopAtTheCharacterLimitAndNothingIsCommitted()
    {
        const int limit = 20_000;
        var app = new ApplicationHarness(options => options.TemplateValidationMaxFindingCharactersPerCommand = limit);
        EhrView ehr = await ProvisionAsync(app);
        int commits = app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitWarningCompositionsAsync(app, ehr.EhrId);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.Count.ShouldBeGreaterThan(1);
        errors[^1].ShouldBe(FindingsLimit);
        errors.Take(errors.Count - 1).Sum(e => e.Length).ShouldBeLessThanOrEqualTo(limit);
        errors.Sum(e => e.Length).ShouldBeLessThanOrEqualTo(limit + FindingsLimit.Length);
        app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithMoreFindingsThanTheCommandReports_WhenCreatingIt_ThenTheFindingsStopAtTheCountLimit()
    {
        const int limit = 50;
        var app = new ApplicationHarness(options => options.TemplateValidationMaxFindingsPerCommand = limit);
        EhrView ehr = await ProvisionAsync(app);

        OpenEhrResult<VersionView> result = await app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(Tenant, ehr.EhrId, Named(), AuditInput.Empty), CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.Count.ShouldBe(limit + 1);
        errors[^1].ShouldBe(FindingsLimit);
        errors.Take(limit).ShouldAllBe(e => e.EndsWith("(unaddressable-children)", StringComparison.Ordinal));
    }

    // The default limits report every finding of a contribution of a few warning-heavy COMPOSITIONs.
    [Fact]
    public async Task GivenDefaultLimits_WhenCommittingAContributionWithinThem_ThenEveryFindingIsReported()
    {
        var app = new ApplicationHarness();
        EhrView ehr = await ProvisionAsync(app);

        OpenEhrResult<ContributionView> result = await app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant, ehr.EhrId, [Version(), Version(), Version()], AuditInput.Empty),
            CancellationToken.None);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.Count.ShouldBe(3 * WarningsPerComposition);
        errors.ShouldNotContain(FindingsLimit);
    }

    private static async Task<EhrView> ProvisionAsync(ApplicationHarness app)
    {
        (await app.UploadTemplate.HandleAsync(
            new UploadTemplateCommand(Tenant, OptText.TemplateWithWarnings(TemplateId, WarningsPerComposition)), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
        return await app.CreateEhrAsync(Tenant);
    }

    private static Composition Named()
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = TemplateId };
        return composition;
    }

    private static ContributionVersionInput Version() => new(Named(), null, ApplicationHarness.ChangeType("249"));

    private static Task<OpenEhrResult<ContributionView>> CommitWarningCompositionsAsync(ApplicationHarness app, Guid ehrId) =>
        app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehrId, [.. Enumerable.Range(0, Versions).Select(_ => Version())], AuditInput.Empty),
            CancellationToken.None);
}
