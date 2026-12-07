// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Templates.Tests;

public class TemplateQueryFixtureTests
{
    private const string EvaluationPath = "/content[openEHR-EHR-EVALUATION.test_all_types.v1]/data[at0001]";
    private const string SectionEntries = "/content[openEHR-EHR-SECTION.test_all_types.v1]/items[at0001]/items[at0002]/items";

    [Theory]
    [InlineData("minimal_evaluation", "minimal_evaluation_1", "openEHR-EHR-EVALUATION.minimal.v1")]
    [InlineData("minimal_evaluation", "minimal_evaluation_2", "openEHR-EHR-EVALUATION.minimal.v1")]
    [InlineData("minimal_evaluation", "minimal_evaluation_3", "openEHR-EHR-EVALUATION.minimal.v1")]
    [InlineData("minimal_evaluation", "minimal_evaluation_4", "openEHR-EHR-EVALUATION.minimal.v1")]
    [InlineData("minimal_admin", "minimal_admin_1", "openEHR-EHR-ADMIN_ENTRY.minimal.v1")]
    [InlineData("minimal_admin", "minimal_admin_2", "openEHR-EHR-ADMIN_ENTRY.minimal.v1")]
    [InlineData("minimal_admin", "minimal_admin_3", "openEHR-EHR-ADMIN_ENTRY.minimal.v1")]
    [InlineData("minimal_action_2", "minimal_action2_1", "openEHR-EHR-ACTION.minimal_2.v1")]
    [InlineData("minimal_action_2", "minimal_action2_2", "openEHR-EHR-ACTION.minimal_2.v1")]
    [InlineData("minimal_action_2", "minimal_action2_3", "openEHR-EHR-ACTION.minimal_2.v1")]
    [InlineData("minimal_observation", "minimal_observation_1", "openEHR-EHR-OBSERVATION.minimal.v1")]
    [InlineData("minimal_observation", "minimal_observation_2", "openEHR-EHR-OBSERVATION.minimal.v1")]
    [InlineData("minimal_observation", "minimal_observation_3", "openEHR-EHR-OBSERVATION.minimal.v1")]
    [InlineData("minimal_observation", "minimal_observation_4", "openEHR-EHR-OBSERVATION.minimal.v1")]
    public void GivenMatchingMinimalCnfQueryPair_WhenValidating_ThenOriginalPassesAndAnEntryIdentityMutationFails(
        string opt, string fixture, string archetypeId)
    {
        var template = Fixtures.Parse($"valid_templates/minimal/{opt}.opt");
        var composition = Load(fixture);
        Findings(composition, template).ShouldBeEmpty();

        composition.Content!.Single().ArchetypeDetails!.ArchetypeId!.Value = "not-the-entry-archetype";
        Findings(composition, template).ShouldBe([($"/content[{archetypeId}]/archetype_details/archetype_id", "archetype-id")]);
    }

    [Theory]
    [InlineData("minimal_instruction_1")]
    [InlineData("minimal_instruction_2")]
    [InlineData("minimal_instruction_3")]
    [InlineData("minimal_instruction_4")]
    public void GivenCnfInstruction_WhenValidating_ThenTheExactPatternTextOrARegexMatchPasses(string fixture)
    {
        var template = Fixtures.Parse("valid_templates/minimal/minimal_instruction.opt");
        var composition = Load(fixture);
        const string path = "/content[openEHR-EHR-INSTRUCTION.minimal.v1]/activities[at0001]/action_archetype_id";
        var activity = composition.Content!.OfType<Instruction>().Single().Activities!.Single();
        activity.ActionArchetypeId.ShouldBe(@"openEHR-EHR-ACTION\.minimal\.v1");
        Findings(composition, template).ShouldBeEmpty();

        activity.ActionArchetypeId = "openEHR-EHR-ACTION.minimal.v1";
        Findings(composition, template).ShouldBeEmpty();

        activity.ActionArchetypeId = "prefix-openEHR-EHR-ACTION.minimal.v1";
        Findings(composition, template).ShouldBe([(path, "primitive")]);

        activity.ActionArchetypeId = "openEHR-EHR-ACTION.minimal.v1";
        Findings(composition, template).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("[", "[")]
    [InlineData(")(", ")(")]
    [InlineData("zzz)|(.*", "unrelated")]
    public void GivenMalformedActionIdPattern_WhenValidating_ThenThePatternIsRejected(string pattern, string value)
    {
        var xml = File.ReadAllText(Fixtures.FullPath("valid_templates/minimal/minimal_instruction.opt"));
        var template = Fixtures.ParseXml(xml.Replace(
            @"<pattern>openEHR-EHR-ACTION\.minimal\.v1</pattern>", $"<pattern>{pattern}</pattern>", StringComparison.Ordinal));
        var composition = Load("minimal_instruction_1");
        composition.Content!.OfType<Instruction>().Single().Activities!.Single().ActionArchetypeId = value;

        Findings(composition, template).ShouldBe([
            ("/content[openEHR-EHR-INSTRUCTION.minimal.v1]/activities[at0001]/action_archetype_id", "unsupported-constraint"),
        ]);
    }

    [Fact]
    public void GivenAllTypesCnfQueryPair_WhenValidating_ThenDataViolationsAndUnsupportedTerminologyAreDistinguished()
    {
        var template = Fixtures.Parse("valid_templates/all_types/Test_all_types.opt");
        var composition = Load("all_types");
        const string activityPath = SectionEntries + "[openEHR-EHR-INSTRUCTION.test_all_types.v1]/activities[at0001]";
        const string terminologyPath = "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0006]/value/defining_code";
        const string datePath = activityPath + "/description[at0002]/items[at0003]/value/value";
        var activity = SectionEntriesOf(composition).OfType<Instruction>().Single().Activities!.Single();
        var date = activity.Description.ShouldBeOfType<ItemList>().Items!
            .Single(item => item.ArchetypeNodeId == "at0003").Value.ShouldBeOfType<DvDate>();
        activity.ActionArchetypeId.ShouldBe(@"openEHR-EHR-ACTION\.test_all_types\.v1");
        date.Value.ShouldBe("2021-10-18");
        Findings(composition, template).ShouldBe([
            (terminologyPath, "unsupported-constraint"),
            (datePath, "temporal"),
        ]);

        date.Value = "2021-10";
        Findings(composition, template).ShouldBe([(terminologyPath, "unsupported-constraint")]);
    }

    [Theory]
    [InlineData("at0003")]
    [InlineData("at0004")]
    [InlineData("at0005")]
    public void GivenAllTypesInterval_WhenValidating_ThenActualBoundsMustConform(string nodeId)
    {
        var template = Fixtures.Parse("valid_templates/all_types/Test_all_types.opt");
        var composition = Load("all_types");
        var evaluation = composition.Content!.OfType<Evaluation>().Single();
        var item = evaluation.Data.ShouldBeOfType<ItemTree>().Items!.OfType<Element>().Single(e => e.ArchetypeNodeId == nodeId);
        var interval = item.Value.ShouldBeOfType<DvInterval<DvOrdered>>();
        var path = $"{EvaluationPath}/items[{nodeId}]/value";

        TemplateValidator.Validate(composition, template).ShouldNotContain(issue => issue.Path.StartsWith(path, StringComparison.Ordinal));

        interval.Lower = nodeId == "at0003" ? new DvQuantity { Units = "kg" } : new DvCount();
        TemplateValidator.Validate(composition, template).ShouldContain(issue => issue.Path == path && issue.Code == "rm-type");
    }

    [Fact]
    public void GivenAllTypesV2CnfQueryPair_WhenValidating_ThenOnlyTheKnownIssuesAreReported()
    {
        var template = Fixtures.Parse("valid_templates/all_types/Test_all_types_v2.opt");

        Findings(Load("all_types_v2"), template).ShouldBe([
            ("/content[openEHR-EHR-OBSERVATION.test_all_types.v2]/data[at0001]/events[at0002]/data[at0003]/items[at0006]/value/defining_code",
                "unsupported-constraint"),
            (SectionEntries + "[openEHR-EHR-INSTRUCTION.test_all_types.v1]/activities[at0001]/description[at0002]/items[at0003]/value/value",
                "temporal"),
        ]);
    }

    [Fact]
    public void GivenAllTypesTransitionWithoutRuntimeNodeId_WhenValidating_ThenItsNestedStateDeterminesTheAlternative()
    {
        var template = Fixtures.Parse("valid_templates/all_types/Test_all_types.opt");
        var composition = Load("all_types");
        var action = SectionEntriesOf(composition).OfType<Rm.Action>().Single();
        var transition = action.IsmTransition.ShouldNotBeNull();
        var path = SectionEntries + "[openEHR-EHR-ACTION.test_all_types.v1]/ism_transition";

        TemplateValidator.Validate(composition, template).ShouldNotContain(issue => issue.Path.StartsWith(path, StringComparison.Ordinal));

        transition.CurrentState!.DefiningCode!.CodeString = "not-an-allowed-state";
        TemplateValidator.Validate(composition, template).ShouldContain(issue =>
            issue.Path == path + "/current_state/defining_code" && issue.Code == "code-phrase");
    }

    private static List<ContentItem> SectionEntriesOf(Composition composition)
    {
        var root = composition.Content!.OfType<Section>().Single();
        return root.Items!.Single().ShouldBeOfType<Section>().Items!
            .OfType<Section>().Single(item => item.ArchetypeNodeId == "at0002").Items!;
    }

    private static Composition Load(string name) =>
        OpenEhrJson.Deserialize<Composition>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cnf-query-json", name + ".composition.json")));

    private static IEnumerable<(string Path, string Code)> Findings(Composition composition, OperationalTemplate template) =>
        TemplateValidator.Validate(composition, template).Select(issue => (issue.Path, issue.Code));
}
