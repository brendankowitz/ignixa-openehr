// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// F94: a COMPOSITION meeting a value-set code reference (<c>ValueSet/$expand?url=...</c>) is judged by the code
/// membership source pinned for its tenant (<see cref="ITenantCodeMembershipRegistry"/>); a tenant without one is
/// fail-closed, its code an unsupported constraint. The template is the CNF all_types OPT with its one
/// <c>terminology:SNOMED-CT</c> reference rewritten to a value set and its day-forbidding date pattern relaxed, and the
/// composition the CNF all_types one with its code's terminology set to the value set's URL, so that only the code
/// reference decides.
/// </summary>
public sealed class TenantCodeMembershipTests
{
    private const string ValueSetUrl = "http://example.org/vs";
    private const string Code = "968683";
    private const string CodePath = "/content/data/events/data/items/value/defining_code";
    private const string Unsupported = CodePath + ": The OPT uses a constraint this server cannot validate. (unsupported-constraint)";
    private const string NotPermitted = CodePath + ": The terminology or code is not permitted. (code-phrase)";
    private static readonly TenantId TenantA = ApplicationHarness.TenantA;
    private static readonly TenantId TenantB = ApplicationHarness.TenantB;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenNoMembershipSource_WhenCreatingTheComposition_ThenUnprocessableAsAnUnsupportedConstraint()
    {
        EhrView ehr = await ProvisionAsync(TenantA);

        OpenEhrResult<VersionView> result = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(TenantA, ehr.EhrId, ValueSetComposition(), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([Unsupported]);
    }

    [Fact]
    public async Task GivenTheTenantsSourceAffirmsMembership_WhenCreatingTheComposition_ThenItCommits()
    {
        ICodeReferenceMembership source = Source(CodeMembership.Member);
        EhrView ehr = await ProvisionAsync(TenantA);

        OpenEhrResult<VersionView> result = await CreateHandler(Registry(TenantA, source)).HandleAsync(
            new CreateCompositionCommand(TenantA, ehr.EhrId, ValueSetComposition(), AuditInput.Empty), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        source.Received(1).Contains(Arg.Is<CodeReference>(r => r.IsValueSet && r.Name == ValueSetUrl), ValueSetUrl, Code);
    }

    [Fact]
    public async Task GivenTheTenantsSourceDeniesMembership_WhenCreatingTheComposition_ThenUnprocessableAsANotPermittedCode()
    {
        EhrView ehr = await ProvisionAsync(TenantA);

        OpenEhrResult<VersionView> result = await CreateHandler(Registry(TenantA, Source(CodeMembership.NotMember))).HandleAsync(
            new CreateCompositionCommand(TenantA, ehr.EhrId, ValueSetComposition(), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotPermitted]);
    }

    [Fact]
    public async Task GivenTheTenantsSourceCannotDecide_WhenCreatingTheComposition_ThenUnprocessableAsAnUnsupportedConstraint()
    {
        EhrView ehr = await ProvisionAsync(TenantA);

        OpenEhrResult<VersionView> result = await CreateHandler(Registry(TenantA, Source(CodeMembership.Unknown))).HandleAsync(
            new CreateCompositionCommand(TenantA, ehr.EhrId, ValueSetComposition(), AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([Unsupported]);
    }

    [Fact]
    public async Task GivenOnlyTenantAHasASource_WhenTenantBCreatesTheComposition_ThenTenantBIsFailClosed()
    {
        ICodeReferenceMembership source = Source(CodeMembership.Member);
        CreateCompositionHandler handler = CreateHandler(Registry(TenantA, source));
        EhrView ehrA = await ProvisionAsync(TenantA);
        EhrView ehrB = await ProvisionAsync(TenantB);

        OpenEhrResult<VersionView> inB = await handler.HandleAsync(
            new CreateCompositionCommand(TenantB, ehrB.EhrId, ValueSetComposition(), AuditInput.Empty), CancellationToken.None);
        OpenEhrResult<VersionView> inA = await handler.HandleAsync(
            new CreateCompositionCommand(TenantA, ehrA.EhrId, ValueSetComposition(), AuditInput.Empty), CancellationToken.None);

        inB.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([Unsupported]);
        inA.IsSuccess.ShouldBeTrue();
        source.ReceivedCalls().Count().ShouldBe(1);
    }

    [Fact]
    public async Task GivenTheTenantsSourceAffirmsMembership_WhenUpdatingTheComposition_ThenItCommits()
    {
        ITenantCodeMembershipRegistry registry = Registry(TenantA, Source(CodeMembership.Member));
        EhrView ehr = await ProvisionAsync(TenantA);
        VersionView first = (await CreateHandler(registry).HandleAsync(
            new CreateCompositionCommand(TenantA, ehr.EhrId, ValueSetComposition(), AuditInput.Empty), CancellationToken.None)).Value;
        var handler = new UpdateCompositionHandler(
            _app.Store, _app.Store, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, registry);

        OpenEhrResult<VersionView> result = await handler.HandleAsync(
            new UpdateCompositionCommand(TenantA, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, ValueSetComposition(), AuditInput.Empty),
            CancellationToken.None);

        result.Value.Uid.TrunkVersion.ShouldBe(2);
    }

    [Fact]
    public async Task GivenTheTenantsSourceAffirmsMembership_WhenCommittingTheCompositionInAContribution_ThenItCommits()
    {
        EhrView ehr = await ProvisionAsync(TenantA);
        var handler = new CommitContributionHandler(
            _app.Store, _app.Store, _app.Store, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates,
            Registry(TenantA, Source(CodeMembership.Member)), _app.DirectoryGuardrails);

        OpenEhrResult<ContributionView> result = await handler.HandleAsync(
            new CommitContributionCommand(
                TenantA,
                ehr.EhrId,
                [new ContributionVersionInput(ValueSetComposition(), null, ApplicationHarness.ChangeType("249"))],
                AuditInput.Empty),
            CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
    }

    [Fact]
    public async Task GivenNoMembershipSource_WhenCommittingTheCompositionInAContribution_ThenUnprocessableAsAnUnsupportedConstraint()
    {
        EhrView ehr = await ProvisionAsync(TenantA);

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                TenantA,
                ehr.EhrId,
                [new ContributionVersionInput(ValueSetComposition(), null, ApplicationHarness.ChangeType("249"))],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[0]: {Unsupported}"]);
    }

    private static ICodeReferenceMembership Source(CodeMembership answer)
    {
        ICodeReferenceMembership source = Substitute.For<ICodeReferenceMembership>();
        source.Contains(Arg.Any<CodeReference>(), Arg.Any<string>(), Arg.Any<string>()).Returns(answer);
        return source;
    }

    private static TenantCodeMembershipRegistry Registry(TenantId tenantId, ICodeReferenceMembership source) =>
        new(new Dictionary<TenantId, ICodeReferenceMembership> { [tenantId] = source });

    // The all_types composition with its one SNOMED-CT code phrase moved to the value set's URL as its terminology.
    private static Composition ValueSetComposition()
    {
        const string original = "\"value\": \"SNOMED-CT\"";
        string json = CnfFixtures.QueryCompositionJson("all_types");
        json.Split(original, StringSplitOptions.None).Length.ShouldBe(2);
        return OpenEhrJson.Deserialize<Composition>(
            Encoding.UTF8.GetBytes(json.Replace(original, $"\"value\": \"{ValueSetUrl}\"", StringComparison.Ordinal)));
    }

    // The all_types OPT with its code reference rewritten to the value set, and its one day-forbidding date pattern
    // relaxed (the composition's date has a day), provisioned in the tenant, plus an EHR there.
    private async Task<EhrView> ProvisionAsync(TenantId tenantId)
    {
        const string originalReference = "<referenceSetUri>terminology:SNOMED-CT</referenceSetUri>";
        const string originalPattern = "<pattern>yyyy-??-XX</pattern>";
        string xml = CnfFixtures.TemplateXml("valid_templates/all_types/Test_all_types.opt");
        xml.Split(originalReference, StringSplitOptions.None).Length.ShouldBe(2);
        xml.Split(originalPattern, StringSplitOptions.None).Length.ShouldBe(2);
        xml = xml
            .Replace(originalReference, $"<referenceSetUri>ValueSet/$expand?url={ValueSetUrl}</referenceSetUri>", StringComparison.Ordinal)
            .Replace(originalPattern, "<pattern>yyyy-??-??</pattern>", StringComparison.Ordinal);
        (await _app.UploadTemplate.HandleAsync(new UploadTemplateCommand(tenantId, xml), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        return await _app.CreateEhrAsync(tenantId);
    }

    private CreateCompositionHandler CreateHandler(ITenantCodeMembershipRegistry registry) =>
        new(_app.Store, _app.Store, _app.UnitOfWork, _app.SystemIds, _app.Options, _app.Time, _app.Templates, registry);
}
