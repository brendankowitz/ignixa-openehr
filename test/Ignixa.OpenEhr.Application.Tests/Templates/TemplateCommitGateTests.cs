// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// ADR 2612 decision 3 and F39(2): every COMPOSITION a create or update commits, directly or in a contribution, is
/// validated against the operational template it names, provisioned in the tenant, after planning and before any check
/// that needs the store. A missing or unknown template, or any validator issue (an unsupported constraint included, F27),
/// is <see cref="OpenEhrProblem.Unprocessable"/> and nothing is committed.
/// </summary>
public sealed class TemplateCommitGateTests
{
    private const string Marker = "Zq7Secret";

    // A marker that also reads as an RM attribute name (lower-case letters, digits and underscores).
    private const string LowerCaseMarker = "zq7secret";
    private const string MissingTemplate = "/archetype_details/template_id: The composition names no template.";
    private const string UnknownTemplate = "/archetype_details/template_id: The composition's template is not known.";
    private const string WrongCategory = "/category/defining_code: The terminology or code is not permitted. (code-phrase)";
    private const string MinimalEvaluation = "valid_templates/minimal/minimal_evaluation.opt";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    public static TheoryData<string, string> ConformingCnfCompositions => new()
    {
        { "query:minimal_evaluation_1", MinimalEvaluation },
        { "query:minimal_evaluation_2", MinimalEvaluation },
        { "query:minimal_evaluation_3", MinimalEvaluation },
        { "query:minimal_evaluation_4", MinimalEvaluation },
        { "query:minimal_admin_1", "valid_templates/minimal/minimal_admin.opt" },
        { "query:minimal_admin_2", "valid_templates/minimal/minimal_admin.opt" },
        { "query:minimal_admin_3", "valid_templates/minimal/minimal_admin.opt" },
        { "query:minimal_action2_1", "valid_templates/minimal/minimal_action_2.opt" },
        { "query:minimal_action2_2", "valid_templates/minimal/minimal_action_2.opt" },
        { "query:minimal_action2_3", "valid_templates/minimal/minimal_action_2.opt" },
        { "query:minimal_observation_1", "valid_templates/minimal/minimal_observation.opt" },
        { "query:minimal_observation_2", "valid_templates/minimal/minimal_observation.opt" },
        { "query:minimal_observation_3", "valid_templates/minimal/minimal_observation.opt" },
        { "query:minimal_observation_4", "valid_templates/minimal/minimal_observation.opt" },
        { "query:minimal_instruction_1", "valid_templates/minimal/minimal_instruction.opt" },
        { "query:minimal_instruction_2", "valid_templates/minimal/minimal_instruction.opt" },
        { "query:minimal_instruction_3", "valid_templates/minimal/minimal_instruction.opt" },
        { "query:minimal_instruction_4", "valid_templates/minimal/minimal_instruction.opt" },
        { "canonical:nested.en.v1__full", "valid_templates/nested/nested.opt" },
        { "canonical:nested.en.v1__full_without_links", "valid_templates/nested/nested.opt" },
        { "canonical:persistent_minimal.en.v1__full", "valid_templates/minimal_persistent/persistent_minimal.opt" },
        { "canonical:persistent_minimal.en.v1__full_without_links", "valid_templates/minimal_persistent/persistent_minimal.opt" },
        { "canonical:composition_evaluation_test__full", "valid_templates/validation/composition_evaluation_test.opt" },
    };

    // The CNF "invalid_wrong_structure" compositions are not JSON at all, so they never reach a handler.
    [Fact]
    public async Task GivenCnfCompositionWithMoreSectionsThanItsTemplateAllows_WhenCreatingIt_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(Tenant, "valid_templates/validation/cardinality_of_section.opt");

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Load("canonical:cardinality_of_section__full"));

        // Ten SECTIONs where the OPT's content cardinality is 1..1.
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/content: The collection does not satisfy the OPT cardinality. (cardinality)"]);
        _app.UnitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCnfCompositionNamingATemplateThatDoesNotExist_WhenCreatingIt_ThenUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(Tenant, "valid_templates/nested/nested.opt");

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Load("canonical:nested.en.v1__invalid_opt_doesnt_exist"));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([UnknownTemplate]);
    }

    [Theory]
    [MemberData(nameof(ConformingCnfCompositions))]
    public async Task GivenConformingCnfComposition_WhenCreatingIt_ThenItCommits(string composition, string template)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(Tenant, template);

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Load(composition));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        result.Value.Uid.TrunkVersion.ShouldBe(1);
    }

    // The template (CNF valid) writes its ITEM_SINGLE's ELEMENT, at0005, outside any C_ATTRIBUTE. It is the item's
    // constraint: a composition that meets it commits and one whose element is another node does not.
    [Fact]
    public async Task GivenCompositionMeetingTheTemplateWithAnItemOutsideAnAttribute_WhenCreatingIt_ThenItCommits()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(Tenant, CnfFixtures.TemplateWithItemOutsideAnAttribute);

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, SingleElementEvaluation("at0005"));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        result.Value.Uid.TrunkVersion.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCompositionWithAnotherElementThanTheItemOutsideAnAttribute_WhenCreatingIt_ThenOnlyThatMakesItUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(Tenant, CnfFixtures.TemplateWithItemOutsideAnAttribute);

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, SingleElementEvaluation("at0002"));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/content/data/item/archetype_node_id: The node id does not match the OPT constraint. (node-id)"]);
        _app.UnitOfWork.Commits.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("query:all_types", "valid_templates/all_types/Test_all_types.opt")]
    [InlineData("query:all_types_v2", "valid_templates/all_types/Test_all_types_v2.opt")]
    public async Task GivenAllTypesCnfComposition_WhenCreatingIt_ThenUnprocessableForItsDayPrecisionDateAndNothingIsCommitted(string composition, string template)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(Tenant, template);

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Load(composition));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldContain("/content/items/items/items/activities/description/items/value/value: The value is not valid ISO 8601 text or does not satisfy the OPT date and time constraint. (temporal)");
        _app.UnitOfWork.Commits.Count.ShouldBe(1);
    }

    // Schemes other than terminology: and ValueSet/$expand?url= remain unsupported once Core validates those forms.
    [Theory]
    [InlineData("query:all_types", "valid_templates/all_types/Test_all_types.opt")]
    [InlineData("query:all_types_v2", "valid_templates/all_types/Test_all_types_v2.opt")]
    public async Task GivenCompositionMeetingAnUnrecognizedCodeReferenceSet_WhenCreatingIt_ThenUnprocessableAsAnUnsupportedConstraint(string composition, string template)
    {
        const string originalReferenceSet = "<referenceSetUri>terminology:SNOMED-CT</referenceSetUri>";
        const string unrecognizedReferenceSet = "<referenceSetUri>urn:example:unrecognized-reference-set</referenceSetUri>";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        string templateXml = CnfFixtures.TemplateXml(template);
        templateXml.Split(originalReferenceSet, StringSplitOptions.None).Length.ShouldBe(2);
        await ProvisionXmlAsync(
            Tenant,
            templateXml.Replace(originalReferenceSet, unrecognizedReferenceSet, StringComparison.Ordinal));

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Load(composition));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldContain("/content/data/events/data/items/value/defining_code: The OPT uses a constraint this server cannot validate. (unsupported-constraint)");
        _app.UnitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCompositionWithoutTemplateId_WhenCreatingIt_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = null;

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, composition);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([MissingTemplate]);
        _app.UnitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCompositionWithoutArchetypeDetails_WhenCreatingIt_ThenUnprocessable()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails = null;

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, composition);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([MissingTemplate]);
    }

    [Fact]
    public async Task GivenCompositionNamingAnUnknownTemplate_WhenCreatingIt_ThenUnprocessableWithoutTheTemplateId()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = Marker + ".en.v1" };

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, composition);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([UnknownTemplate]);
        _app.UnitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCompositionBreakingItsTemplate_WhenCreatingIt_ThenUnprocessableNamingThePathAndRule()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, PersistentCategory(OpenEhrTestRm.Composition()));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([WrongCategory]);
        _app.UnitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCompositionBreakingItsTemplate_WhenUpdatingIt_ThenUnprocessableAndTheLatestVersionIsUnchanged()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView first = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, PersistentCategory(OpenEhrTestRm.Composition()), AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([WrongCategory]);
        (await GetLatestAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenUnknownEhrAndUnknownTemplate_WhenCreating_ThenTheTemplateIsCheckedBeforeTheStore()
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = "not-provisioned" };

        OpenEhrResult<VersionView> result = await CreateAsync(Guid.NewGuid(), composition);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([UnknownTemplate]);
    }

    [Fact]
    public async Task GivenTemplateProvisionedOnlyInTenantA_WhenTenantBCommitsAComposition_ThenUnprocessableInBAndCommittedInA()
    {
        await ProvisionAsync(ApplicationHarness.TenantA, MinimalEvaluation);
        EhrView ehrA = await _app.CreateEhrAsync(ApplicationHarness.TenantA);
        EhrView ehrB = await _app.CreateEhrAsync(ApplicationHarness.TenantB);

        OpenEhrResult<VersionView> inB = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(ApplicationHarness.TenantB, ehrB.EhrId, Load("query:minimal_evaluation_1"), AuditInput.Empty),
            CancellationToken.None);
        OpenEhrResult<VersionView> inA = await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(ApplicationHarness.TenantA, ehrA.EhrId, Load("query:minimal_evaluation_1"), AuditInput.Empty),
            CancellationToken.None);

        inB.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([UnknownTemplate]);
        inA.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenTenantAUsedItsTemplate_WhenTenantBCommitsACompositionOfIt_ThenUnprocessable()
    {
        await ProvisionAsync(ApplicationHarness.TenantA, MinimalEvaluation);
        EhrView ehrA = await _app.CreateEhrAsync(ApplicationHarness.TenantA);
        EhrView ehrB = await _app.CreateEhrAsync(ApplicationHarness.TenantB);
        (await _app.CreateComposition.HandleAsync(
            new CreateCompositionCommand(ApplicationHarness.TenantA, ehrA.EhrId, Load("query:minimal_evaluation_1"), AuditInput.Empty),
            CancellationToken.None)).IsSuccess.ShouldBeTrue();

        OpenEhrResult<ContributionView> inB = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                ApplicationHarness.TenantB,
                ehrB.EhrId,
                [new ContributionVersionInput(Load("query:minimal_evaluation_1"), null, Audit("249"))],
                AuditInput.Empty),
            CancellationToken.None);

        inB.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[0]: {UnknownTemplate}"]);
    }

    // The catalog caches by tenant and template id: one id with different constraints in each tenant, both cached, is
    // judged by each tenant's own template, whichever tenant warmed and committed first.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenTenantsProvisioningOneTemplateIdDifferently_WhenBothCachesAreWarm_ThenEachTenantJudgesByItsOwnTemplate(bool tenantAFirst)
    {
        const string templateId = "ignixa_tenant_specific.en.v1";
        await ProvisionXmlAsync(ApplicationHarness.TenantA, OptText.TestTemplate(templateId, string.Empty));
        await ProvisionXmlAsync(ApplicationHarness.TenantB, OptText.TestTemplate(templateId, UidConstraint(0, 0)));
        TenantId[] order = tenantAFirst ? [ApplicationHarness.TenantA, ApplicationHarness.TenantB] : [ApplicationHarness.TenantB, ApplicationHarness.TenantA];
        Dictionary<TenantId, Guid> ehrs = [];
        foreach (TenantId tenant in order)
        {
            ehrs[tenant] = (await _app.CreateEhrAsync(tenant)).EhrId;
            (await _app.Templates.GetAsync(tenant, templateId, CancellationToken.None)).ShouldNotBeNull();
        }

        Dictionary<TenantId, OpenEhrResult<VersionView>> results = [];
        foreach (TenantId tenant in order)
        {
            results[tenant] = await _app.CreateComposition.HandleAsync(
                new CreateCompositionCommand(tenant, ehrs[tenant], Named(templateId), AuditInput.Empty), CancellationToken.None);
        }

        results[ApplicationHarness.TenantA].IsSuccess.ShouldBeTrue();
        results[ApplicationHarness.TenantB].Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/uid: The presence of the attribute does not satisfy the OPT existence. (existence)"]);
    }

    [Fact]
    public async Task GivenContributionWithOneVersionBreakingItsTemplate_WhenCommitting_ThenUnprocessableAndNothingIsApplied()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView existing = await _app.CreateCompositionAsync(Tenant, ehr.EhrId, "Existing");
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(OpenEhrTestRm.Composition("New"), null, Audit("249")),
            new ContributionVersionInput(PersistentCategory(OpenEhrTestRm.Composition("Changed")), existing.Uid, Audit("251")),
            new ContributionVersionInput(OpenEhrTestRm.EhrStatus(), ehr.EhrStatus.Uid, Audit("251")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[1]: {WrongCategory}"]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await GetLatestAsync(ehr.EhrId, existing.Uid.ObjectIdPart)).Uid.Value.ShouldBe(existing.Uid.Value);
        (await _app.GetEhr.HandleAsync(new GetEhrQuery(Tenant, ehr.EhrId), CancellationToken.None))
            .Value.EhrStatus.Uid.Value.ShouldBe(ehr.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenContributionWithSeveralVersionsBreakingTheirTemplates_WhenCommitting_ThenEveryVersionIsReported()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        Composition unknown = OpenEhrTestRm.Composition();
        unknown.ArchetypeDetails!.TemplateId = new TemplateId { Value = "not-provisioned" };

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(PersistentCategory(OpenEhrTestRm.Composition()), null, Audit("249")),
            new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249")),
            new ContributionVersionInput(unknown, null, Audit("249")));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe([$"versions[0]: {WrongCategory}", $"versions[2]: {UnknownTemplate}"]);
    }

    [Fact]
    public async Task GivenUsedContributionUidAndABrokenVersion_WhenCommitting_ThenTheTemplateIsCheckedBeforeTheUid()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var uid = Guid.Parse("3e9f6c1a-8b2d-4f7e-a5c4-1d0b9e8f7a6c");
        (await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, [new ContributionVersionInput(OpenEhrTestRm.Composition(), null, Audit("249"))], AuditInput.Empty, uid),
            CancellationToken.None)).IsSuccess.ShouldBeTrue();

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant, ehr.EhrId, [new ContributionVersionInput(PersistentCategory(OpenEhrTestRm.Composition()), null, Audit("249"))], AuditInput.Empty, uid),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([$"versions[0]: {WrongCategory}"]);
    }

    [Fact]
    public async Task GivenContributionOfEhrStatusAndDelete_WhenCommitting_ThenNoTemplateIsRequired()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        VersionView existing = await _app.CreateCompositionAsync(Tenant, ehr.EhrId);
        EhrStatus status = OpenEhrTestRm.EhrStatus();

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(status, ehr.EhrStatus.Uid, Audit("251")),
            new ContributionVersionInput(null, existing.Uid, Audit("523")));

        result.Value.Versions.Count.ShouldBe(2);
    }

    // The validator locates an entry by its archetype_node_id when that reads as a node id, and the node id is the
    // client's (and, when it matches, the template's, which is submitted text too); the reported path keeps only RM
    // attribute names and list positions.
    [Fact]
    public async Task GivenSubmittedValuesBreakingTheTemplate_WhenCommitting_ThenNoErrorEchoesThem()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionAsync(Tenant, MinimalEvaluation);
        Composition renamed = Load("query:minimal_evaluation_1");
        var entry = (Evaluation)renamed.Content!.Single();
        entry.ArchetypeNodeId = $"openEHR-EHR-EVALUATION.{Marker}.v1";
        entry.ArchetypeDetails!.ArchetypeId = new ArchetypeId { Value = entry.ArchetypeNodeId };
        Composition revalued = Load("query:minimal_evaluation_1");
        var quantity = (DvQuantity)((Element)((ItemTree)((Evaluation)revalued.Content!.Single()).Data!).Items!.Single()).Value!;
        quantity.Units = Marker;

        OpenEhrResult<ContributionView> result = await CommitAsync(
            ehr.EhrId,
            new ContributionVersionInput(renamed, null, Audit("249")),
            new ContributionVersionInput(revalued, null, Audit("249")));

        IReadOnlyList<string> errors = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;
        errors.ShouldBe([
            "versions[0]: /content/archetype_node_id: The node id does not match the OPT constraint. (node-id)",
            "versions[1]: /content/data/items/value: The quantity units, magnitude or precision are not permitted together. (quantity)",
        ]);
        errors.ShouldAllBe(e => !e.Contains(Marker, StringComparison.Ordinal));
    }

    // An archetype id the template declares, and the composition repeats, is OPT text: no predicate is reported.
    [Fact]
    public async Task GivenTemplateArchetypeIdInTheFailingPath_WhenCreatingAComposition_ThenTheErrorDoesNotEchoIt()
    {
        string archetypeId = $"openEHR-EHR-EVALUATION.{Marker}.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(
            Tenant, CnfFixtures.TemplateXml(MinimalEvaluation).Replace("openEHR-EHR-EVALUATION.minimal.v1", archetypeId, StringComparison.Ordinal));
        Composition composition = Load("query:minimal_evaluation_1");
        var entry = (Evaluation)composition.Content!.Single();
        entry.ArchetypeNodeId = archetypeId;
        entry.ArchetypeDetails!.ArchetypeId = new ArchetypeId { Value = archetypeId };
        ((DvQuantity)((Element)((ItemTree)entry.Data!).Items!.Single()).Value!).Units = "not-a-unit";

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, composition);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([
            "/content/data/items/value: The quantity units, magnitude or precision are not permitted together. (quantity)",
        ]);
    }

    // Core reports an internal reference at the path of its declaration, built from the OPT's own node ids and attribute
    // names; the error names only the template ("/").
    [Fact]
    public async Task GivenInternalReferenceWithTemplateTextInItsNodeIdAndTarget_WhenCreatingACompositionOfIt_ThenNoErrorEchoesIt()
    {
        const string templateId = "ignixa_reference_node.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(Tenant, OptText.TestTemplate(
            templateId,
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>context</rm_attribute_name><existence>{OptText.Interval(0, 1)}</existence>"
            + "<children xsi:type=\"ARCHETYPE_INTERNAL_REF\"><rm_type_name>EVENT_CONTEXT</rm_type_name>"
            + $"<occurrences>{OptText.Interval(0, 1)}</occurrences><node_id>at0001{Marker}</node_id><target_path>/{Marker}</target_path></children></attributes>"));

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/: The template has an internal reference that cannot be resolved. (internal-reference)"]);
    }

    // Unknown-attribute findings are reported at template level because their path contains an unverified OPT name.
    [Fact]
    public async Task GivenTemplateConstrainingAnUnknownAttribute_WhenCreatingACompositionOfIt_ThenTheErrorDoesNotEchoItsName()
    {
        const string templateId = "ignixa_unknown_attribute.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(Tenant, OptText.TestTemplate(
            templateId,
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{LowerCaseMarker}</rm_attribute_name>"
            + $"<existence>{OptText.Interval(0, 1)}</existence></attributes>"));

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/: The OPT constrains an attribute the RM type does not have. (unknown-attribute)"]);
    }

    [Fact]
    public async Task GivenUnknownAttributeNameEndingInBracketedDigits_WhenCreatingAComposition_ThenTheErrorDoesNotEchoItOrTreatItAsAPathPosition()
    {
        const string templateId = "ignixa_unknown_attribute_position.en.v1";
        const string marker = "content[4242424242]";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(Tenant, OptText.TestTemplate(
            templateId,
            $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>{marker}</rm_attribute_name>"
            + $"<existence>{OptText.Interval(0, 1)}</existence></attributes>"));

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        string error = result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.Single();
        error.ShouldBe("/: The OPT constrains an attribute the RM type does not have. (unknown-attribute)");
        error.ShouldNotContain(marker);
        error.ShouldNotContain("4242424242");
    }

    // A parser warning names the constraint it dropped (its RM type and node id), which is text from an uploaded OPT;
    // the error keeps only the warning's position and code.
    [Fact]
    public async Task GivenTemplateWhoseParserWarningQuotesItsText_WhenCreatingACompositionOfIt_ThenTheErrorHasOnlyThePositionAndCode()
    {
        const string templateId = "ignixa_warning.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        string xml = OptText.TestTemplate(
            templateId,
            $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>DV_TEXT_{Marker}</rm_type_name>"
            + $"<occurrences>{OptText.Interval(1, 1)}</occurrences><node_id>at0001{Marker}</node_id></children>");
        await ProvisionXmlAsync(Tenant, xml);
        (int line, int position) = OptText.PositionOf(xml, "children xsi:type=\"C_COMPLEX_OBJECT\"");

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([
            $"/: OPT line {line}, position {position}: The template has a constraint outside any attribute, which is not applied. (unaddressable-children)",
        ]);
    }

    // Each parser warning is reported once, at its own position, however many the template has.
    [Fact]
    public async Task GivenTemplateWithManyParserWarnings_WhenCreatingACompositionOfIt_ThenEachIsReportedAtItsOwnPosition()
    {
        const string templateId = "ignixa_warnings.en.v1";
        const int count = 200;
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        string[] children = [.. Enumerable.Range(1, count).Select(OptText.WarningChild)];
        string xml = OptText.TemplateWithWarnings(templateId, count);
        await ProvisionXmlAsync(Tenant, xml);

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([.. children.Select(child =>
        {
            (int line, int position) = OptText.PositionOf(xml, child);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"/: OPT line {line}, position {position}: The template has a constraint outside any attribute, which is not applied. (unaddressable-children)");
        })]);
    }

    // The validator's messages can quote the OPT: the RM type a constraint names, an internal reference's target path.
    [Theory]
    [InlineData("rm type", "/: The RM type is not one the OPT permits. (rm-type)")]
    [InlineData("internal reference", "/: The template has an internal reference that cannot be resolved. (internal-reference)")]
    public async Task GivenTemplateTextInAValidatorMessage_WhenCreatingACompositionOfIt_ThenTheErrorIsTheCodesFixedSentence(
        string constraint, string expected)
    {
        const string templateId = "ignixa_quoted.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        string xml = constraint == "rm type"
            ? OptText.ReplaceFirst(
                OptText.TestTemplate(templateId, string.Empty), "<rm_type_name>COMPOSITION</rm_type_name>", $"<rm_type_name>{Marker}</rm_type_name>")
            : OptText.TestTemplate(
                templateId,
                $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>context</rm_attribute_name><existence>{OptText.Interval(0, 1)}</existence>"
                + "<children xsi:type=\"ARCHETYPE_INTERNAL_REF\"><rm_type_name>EVENT_CONTEXT</rm_type_name>"
                + $"<occurrences>{OptText.Interval(0, 1)}</occurrences><node_id/><target_path>/{Marker}</target_path></children></attributes>");
        await ProvisionXmlAsync(Tenant, xml);

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([expected]);
    }

    // An OPT may constrain COMPOSITION.uid. The server assigns the uid, so the template judges the uid that is stored:
    // a create's content has none and a client's update may carry another form of it.
    [Fact]
    public async Task GivenTemplateRequiringTheUid_WhenCreatingACompositionWithoutOne_ThenItCommitsWithTheAssignedUid()
    {
        const string templateId = "ignixa_uid_required.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(Tenant, OptText.TestTemplate(templateId, UidConstraint(1, 1)));

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        VersionView stored = await GetLatestAsync(ehr.EhrId, result.Value.Uid.ObjectIdPart);
        stored.Data.ShouldNotBeNull().Uid.ShouldNotBeNull().Value.ShouldBe(result.Value.Uid.Value);
    }

    [Fact]
    public async Task GivenTemplateRequiringTheUid_WhenCreatingACompositionInAContribution_ThenItCommits()
    {
        const string templateId = "ignixa_uid_required.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(Tenant, OptText.TestTemplate(templateId, UidConstraint(1, 1)));

        OpenEhrResult<ContributionView> result = await CommitAsync(ehr.EhrId, new ContributionVersionInput(Named(templateId), null, Audit("249")));

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
    }

    [Fact]
    public async Task GivenTemplateForbiddingTheUid_WhenCreatingAComposition_ThenUnprocessableAndNothingIsCommitted()
    {
        const string templateId = "ignixa_uid_forbidden.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(Tenant, OptText.TestTemplate(templateId, UidConstraint(0, 0)));
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateAsync(ehr.EhrId, Named(templateId));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["/uid: The presence of the attribute does not satisfy the OPT existence. (existence)"]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // ITS-REST lets an update name its object by the bare object uid (a HIER_OBJECT_ID); the server stores the new
    // version's OBJECT_VERSION_ID, and that is what the template requires.
    [Fact]
    public async Task GivenTemplateRequiringAVersionUid_WhenUpdatingWithTheBareObjectUid_ThenItCommitsTheNextVersion()
    {
        const string templateId = "ignixa_uid_version.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        await ProvisionXmlAsync(Tenant, OptText.TestTemplate(templateId, UidConstraint(1, 1, "OBJECT_VERSION_ID")));
        VersionView first = (await CreateAsync(ehr.EhrId, Named(templateId))).Value;
        Composition update = Named(templateId);
        update.Uid = HierObjectId.Parse(first.Uid.ObjectIdPart);

        OpenEhrResult<VersionView> result = await _app.UpdateComposition.HandleAsync(
            new UpdateCompositionCommand(Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, update, AuditInput.Empty),
            CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : string.Join(Environment.NewLine, ((OpenEhrProblem.Unprocessable)result.Problem).Errors));
        result.Value.Uid.TrunkVersion.ShouldBe(2);
        (await GetLatestAsync(ehr.EhrId, first.Uid.ObjectIdPart)).Data!.Uid!.Value.ShouldBe(result.Value.Uid.Value);
    }

    // Stored text that no longer parses is the server's fault, not the client's: the commit fails with the catalog's
    // typed exception rather than a finding, and nothing is committed.
    [Fact]
    public async Task GivenStoredTemplateTextThatDoesNotParse_WhenCreatingACompositionOfIt_ThenStoredTemplateUnparseableAndNothingIsCommitted()
    {
        const string templateId = "ignixa_unparseable_gate.en.v1";
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        (await _app.Store.AddAsync(
            Tenant,
            new TemplateRecord(templateId, $"<template xmlns=\"http://schemas.openehr.org/v1\"><{Marker}>", Marker, "openEHR-EHR-COMPOSITION.minimal.v1", _app.Time.Now),
            CancellationToken.None)).ShouldBeTrue();
        int commits = _app.UnitOfWork.Commits.Count;

        await Should.ThrowAsync<StoredTemplateUnparseableException>(() => CreateAsync(ehr.EhrId, Named(templateId)));

        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private static Composition Named(string templateId)
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = templateId };
        return composition;
    }

    // COMPOSITION.uid with the existence lower..upper and, given rmType, a 1..1 object of that type.
    private static string UidConstraint(int lower, int upper, string? rmType = null) =>
        $"<attributes xsi:type=\"C_SINGLE_ATTRIBUTE\"><rm_attribute_name>uid</rm_attribute_name><existence>{OptText.Interval(lower, upper)}</existence>"
        + (rmType is null
            ? string.Empty
            : $"<children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>{rmType}</rm_type_name><occurrences>{OptText.Interval(1, 1)}</occurrences><node_id/></children>")
        + "</attributes>";

    private static Composition PersistentCategory(Composition composition)
    {
        composition.Category = ApplicationHarness.OpenEhrCoded("431", "persistent");
        return composition;
    }

    private static Composition Load(string fixture)
    {
        string[] parts = fixture.Split(':');
        return parts[0] == "query" ? CnfFixtures.QueryComposition(parts[1]) : CnfFixtures.CanonicalComposition(parts[1]);
    }

    /// <summary>
    /// The CNF composition of <see cref="CnfFixtures.TemplateWithItemOutsideAnAttribute"/> with only its single-element
    /// evaluation, under the name the template requires, whose one element has the node id <paramref name="elementNodeId"/>.
    /// </summary>
    private static Composition SingleElementEvaluation(string elementNodeId)
    {
        Composition composition = Load("canonical:clinical_content_validation__full");
        Evaluation evaluation = composition.Content!.OfType<Evaluation>()
            .Single(entry => entry.ArchetypeNodeId == "openEHR-EHR-EVALUATION.validation_evaliation_test.v0");
        evaluation.Name!.Value = "Validation evaluation wth single";
        ((ItemSingle)evaluation.Data!).Item!.ArchetypeNodeId = elementNodeId;
        composition.Content = [evaluation];
        return composition;
    }

    private static AuditInput Audit(string changeType) => ApplicationHarness.ChangeType(changeType);

    private Task ProvisionAsync(TenantId tenantId, string template) => ProvisionXmlAsync(tenantId, CnfFixtures.TemplateXml(template));

    private async Task ProvisionXmlAsync(TenantId tenantId, string optXml)
    {
        OpenEhrResult<TemplateView> result = await _app.UploadTemplate.HandleAsync(
            new UploadTemplateCommand(tenantId, optXml), CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
    }

    private Task<OpenEhrResult<VersionView>> CreateAsync(Guid ehrId, Composition composition) =>
        _app.CreateComposition.HandleAsync(new CreateCompositionCommand(Tenant, ehrId, composition, AuditInput.Empty), CancellationToken.None);

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        _app.CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);

    private async Task<VersionView> GetLatestAsync(Guid ehrId, string objectId) =>
        (await _app.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehrId, objectId, null), CancellationToken.None)).Value;
}
