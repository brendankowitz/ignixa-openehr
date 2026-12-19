// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The template check of one command looks up at most
/// <see cref="OpenEhrApplicationOptions.TemplateValidationMaxTemplatesPerCommand"/> distinct templates, each once however
/// many versions name it, provisioned or not. A version naming one more ends the check with one fixed finding at
/// <c>/</c>, before that template is read; the command is <see cref="OpenEhrProblem.Unprocessable"/> and nothing is
/// committed.
/// </summary>
public sealed class TemplateLookupLimitTests
{
    private const string TemplatesLimit = "/: The request names more templates than the server checks per request.";
    private const string UnknownTemplate = "/archetype_details/template_id: The composition's template is not known.";
    private const string First = "ignixa_lookup_first.en.v1";
    private const string Second = "ignixa_lookup_second.en.v1";
    private const string Third = "ignixa_lookup_third.en.v1";
    private const string Unknown = "ignixa_lookup_unknown.en.v1";
    private const string OtherUnknown = "ignixa_lookup_other_unknown.en.v1";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;

    private readonly ApplicationHarness _app = new(options => options.TemplateValidationMaxTemplatesPerCommand = 2);
    private readonly CountingTemplateStore _store;
    private readonly CommitContributionHandler _handler;

    public TemplateLookupLimitTests()
    {
        _store = new CountingTemplateStore(_app.Store);
        _handler = new CommitContributionHandler(
            _app.Store, _app.Store, _app.Store, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, new TemplateCatalog(_store, _app.Options), _app.CodeMemberships, _app.DirectoryGuardrails);
        foreach (string templateId in (string[])[First, Second, Third])
        {
            _app.UploadTemplate
                .HandleAsync(new UploadTemplateCommand(Tenant, OptText.TestTemplate(templateId, string.Empty)), CancellationToken.None)
                .GetAwaiter().GetResult().IsSuccess.ShouldBeTrue();
        }
    }

    [Fact]
    public async Task GivenContributionNamingMoreDistinctTemplatesThanTheLimit_WhenCommitting_ThenUnprocessableAndTheExtraTemplateIsNeverRead()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, First, Second, Third);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([TemplatesLimit]);
        _store.ReadsOf(Third).ShouldBe(0);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenContributionRepeatingAsManyTemplatesAsTheLimit_WhenCommitting_ThenEachIsReadOnceAndEveryVersionCommits()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, First, Second, First, Second, First);

        result.Value.Versions.Count.ShouldBe(5);
        _store.ReadsOf(First).ShouldBe(1);
        _store.ReadsOf(Second).ShouldBe(1);
    }

    // An unknown template is not cached by the catalog, so only the command's own lookups keep it to one read.
    [Fact]
    public async Task GivenContributionRepeatingAnUnknownTemplate_WhenCommitting_ThenItIsReadOnceAndEachVersionReportsIt()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, Unknown, Unknown, Unknown);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe([$"versions[0]: {UnknownTemplate}", $"versions[1]: {UnknownTemplate}", $"versions[2]: {UnknownTemplate}"]);
        _store.ReadsOf(Unknown).ShouldBe(1);
    }

    [Fact]
    public async Task GivenContributionNamingUnknownTemplatesUpToTheLimit_WhenItNamesOneMore_ThenTheUnknownAreReportedAndTheCheckEnds()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, Unknown, OtherUnknown, First);

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.ShouldBe([$"versions[0]: {UnknownTemplate}", $"versions[1]: {UnknownTemplate}", TemplatesLimit]);
        errors.ShouldAllBe(e => !e.Contains("ignixa_lookup", StringComparison.Ordinal));
        _store.ReadsOf(First).ShouldBe(0);
    }

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params string[] templateIds) =>
        _handler.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehrId,
                [.. templateIds.Select(templateId => new ContributionVersionInput(Named(templateId), null, ApplicationHarness.ChangeType("249")))],
                AuditInput.Empty),
            CancellationToken.None);

    private static Composition Named(string templateId)
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = templateId };
        return composition;
    }
}
