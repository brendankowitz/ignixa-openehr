// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.MappingFiles;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Cross-file rules: names, context references, sub-contexts and slots. A context breaking any of them is not exposed.</summary>
public class ContextRuleTests
{
    private const string Obs = "OBSERVATION.o";
    private const string Cluster = "CLUSTER.c";
    private const string Composition = "COMPOSITION.k";

    [Fact]
    public void GivenValidContext_WhenLoading_ThenResolvedWithStartModelsAndNoIssues()
    {
        var result = Load(ModelFile(Obs, $"- name: slot\n  slotArchetype: {Cluster}\n"), ModelFile(Cluster, string.Empty), ContextFile("C", Obs, [Obs, Cluster]));

        result.Issues.ShouldBeEmpty();
        result.HasFatal.ShouldBeFalse();
        result.Repository.TryGetContext("C", out var context).ShouldBeTrue();
        context.Start.Name.ShouldBe(Obs);
        context.Models.Keys.ShouldBe([Obs, Cluster], ignoreOrder: true);
        context.TryResolveSlotArchetype(Cluster, out var slot).ShouldBeTrue();
        slot.ShouldBeSameAs(context.Models[Cluster]);
        context.TryResolveSlotArchetype("CLUSTER.other", out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenStartNotListedInArchetypes_WhenLoading_ThenFatalContextRuleAtStart()
    {
        var result = Load(ModelFile(Obs, string.Empty), ModelFile(Cluster, string.Empty), ContextFile("C", Cluster, [Obs]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ContextRule, PathOf("C"), "/context/start")]);
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenArchetypeWithNoModel_WhenLoading_ThenFatalUnresolvedReferenceAtTheEntry()
    {
        var result = Load(ModelFile(Obs, string.Empty), ContextFile("C", Obs, [Obs, "CLUSTER.missing"]));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.UnresolvedReference, PathOf("C"), "/context/archetypes/1", 16, 7));
        issue.Message.ShouldContain("CLUSTER.missing");
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenArchetypeNamingAnExtension_WhenLoading_ThenFatalUnresolvedReference()
    {
        var result = Load(ModelFile(Obs, string.Empty), ExtensionFile("E", Obs, "- name: a\n  extension: add\n"), ContextFile("C", Obs, [Obs, "E"]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, PathOf("C"), "/context/archetypes/1")]);
    }

    [Fact]
    public void GivenExtensionThatDoesNotExist_WhenLoading_ThenFatalUnresolvedReference()
    {
        var result = Load(ModelFile(Obs, string.Empty), ContextFile("C", Obs, [Obs], ["E.missing"]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, PathOf("C"), "/context/extensions/0")]);
    }

    [Fact]
    public void GivenExtensionsEntryNamingAModel_WhenLoading_ThenFatalUnresolvedReference()
    {
        var result = Load(ModelFile(Obs, string.Empty), ModelFile(Cluster, string.Empty), ContextFile("C", Obs, [Obs, Cluster], [Cluster]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, PathOf("C"), "/context/extensions/0")]);
    }

    [Fact]
    public void GivenExtensionOfAModelNotInTheContext_WhenLoading_ThenFatalContextRuleAtTheExtension()
    {
        var result = Load(
            ModelFile(Obs, string.Empty),
            ModelFile(Cluster, string.Empty),
            ExtensionFile("E", Cluster, "- name: a\n  extension: add\n"),
            ContextFile("C", Obs, [Obs], ["E"]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ContextRule, PathOf("C"), "/context/extensions/0")]);
        result.Issues[0].Message.ShouldContain(Cluster);
    }

    [Fact]
    public void GivenSubContextThatDoesNotExist_WhenLoading_ThenFatalUnresolvedReference()
    {
        var result = Load(ModelFile(Obs, string.Empty), ContextFile("C", Obs, [Obs], contexts: ["S.missing"]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, PathOf("C"), "/context/contexts/0")]);
    }

    [Fact]
    public void GivenEntryListedTwice_WhenLoading_ThenFatalContextRuleAtTheRepeat()
    {
        var result = Load(ModelFile(Obs, string.Empty), ContextFile("C", Obs, [Obs, Obs]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ContextRule, PathOf("C"), "/context/archetypes/1")]);
    }

    [Fact]
    public void GivenCycleInContexts_WhenLoading_ThenEveryContextOnTheCycleFailsAndDependentsAreRejected()
    {
        var result = Load(
            ModelFile(Obs, string.Empty),
            ContextFile("A", Obs, [Obs], contexts: ["B"]),
            ContextFile("B", Obs, [Obs], contexts: ["A"]),
            ContextFile("D", Obs, [Obs], contexts: ["A"]),
            ContextFile("U", Obs, [Obs]));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.ContextRule, PathOf("A"), "/context/contexts/0"),
            (FhirConnectIssueCodes.ContextRule, PathOf("B"), "/context/contexts/0"),
            (FhirConnectIssueCodes.DependencyRejected, PathOf("D"), "/context/contexts/0"),
        ]);
        result.Repository.Contexts.Keys.ShouldBe(["U"]);
    }

    [Fact]
    public void GivenContextListingItself_WhenLoading_ThenFatalContextRule()
    {
        var result = Load(ModelFile(Obs, string.Empty), ContextFile("A", Obs, [Obs], contexts: ["A"]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ContextRule, PathOf("A"), "/context/contexts/0")]);
    }

    [Fact]
    public void GivenSubContextListedByNoContext_WhenLoading_ThenFatalContextRuleAtScope()
    {
        var result = Load(ModelFile(Obs, string.Empty), ContextFile("S", Obs, [Obs], sub: true));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.ContextRule, "/context/scope", 10));
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenSlotArchetypeNotListedInTheContext_WhenLoading_ThenFatalContextRuleInTheModelFile()
    {
        var model = ModelFile(Obs, $"""
            - name: ref
              with:
                openehr: $reference
              reference:
                resourceType: Observation
                mappings:
                  - name: slot
                    slotArchetype: {Cluster}
            """);

        var result = Load(model, ModelFile(Cluster, string.Empty), ContextFile("C", Obs, [Obs]));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File, issue.Pointer, issue.Line, issue.Column).ShouldBe(
            (FhirConnectIssueCodes.ContextRule, PathOf(Obs), "/mappings/0/reference/mappings/0/slotArchetype", 19, 9));
        issue.Message.ShouldContain(Cluster);
        issue.Message.ShouldContain("'C'");
    }

    [Fact]
    public void GivenSlotArchetypeAddedByAnExtensionAndNotInTheContext_WhenLoading_ThenFatalContextRuleInTheExtensionFile()
    {
        var result = Load(
            ModelFile(Obs, string.Empty),
            ModelFile(Cluster, string.Empty),
            ExtensionFile("E", Obs, $"- name: added\n  extension: add\n  slotArchetype: {Cluster}\n"),
            ContextFile("C", Obs, [Obs], ["E"]));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.ContextRule, PathOf("E"), "/mappings/0/slotArchetype", 13));
    }

    [Fact]
    public void GivenSlotContextNotDeclaredInContexts_WhenLoading_ThenFatalContextRuleAndTheOtherContextStillResolves()
    {
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Cluster, string.Empty),
            ContextFile("C", Obs, [Obs]),
            ContextFile("S", Cluster, [Cluster]));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ContextRule, PathOf(Obs), "/mappings/0/slotContext")]);
        result.Repository.Contexts.Keys.ShouldBe(["S"]);
    }

    [Fact]
    public void GivenSlotContextWithReferencePath_WhenLoading_ThenFatalContextRule()
    {
        var result = Load(
            ModelFile(Obs, "- name: slot\n  with:\n    openehr: $reference/items\n  slotContext: S\n"),
            ModelFile(Cluster, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Cluster, [Cluster], sub: true));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ContextRule, PathOf(Obs), "/mappings/0/slotContext")]);
        result.Repository.Contexts.Keys.ShouldBe(["S"]);
    }

    [Fact]
    public void GivenSubContextWhoseStartSlotsAComposition_WhenLoading_ThenSubFailsAndItsParentIsRejected()
    {
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Cluster, $"- name: comp\n  slotArchetype: {Composition}\n"),
            ModelFile(Composition, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Cluster, [Cluster, Composition], sub: true));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.DependencyRejected, PathOf("C"), "/context/contexts/0"),
            (FhirConnectIssueCodes.ContextRule, PathOf(Cluster), "/mappings/0/slotArchetype"),
        ]);
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenSubContextReachingACompositionThroughAnIntermediateCluster_WhenLoading_ThenFatalContextRuleNamingThePath()
    {
        const string Middle = "CLUSTER.mid";
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Cluster, $"- name: toMiddle\n  slotArchetype: {Middle}\n"),
            ModelFile(Middle, $"- name: comp\n  slotArchetype: {Composition}\n"),
            ModelFile(Composition, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Cluster, [Cluster, Middle, Composition], sub: true));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.DependencyRejected, PathOf("C"), "/context/contexts/0"),
            (FhirConnectIssueCodes.ContextRule, PathOf(Middle), "/mappings/0/slotArchetype"),
        ]);
        result.Issues[1].Message.ShouldContain($"{Cluster} -> {Middle} -> {Composition}");
    }

    [Fact]
    public void GivenSubContextEnteringARootContextWhoseStartSlotsAComposition_WhenLoading_ThenThatSkippedSlotIsAccepted()
    {
        // sub-contexts.adoc: a root context entered via slotContext works nested, and its composition slot is skipped.
        const string Inner = "CLUSTER.inner";
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Cluster, "- name: enter\n  slotContext: T\n"),
            ModelFile(Inner, $"- name: comp\n  slotArchetype: {Composition}\n  followedBy:\n    mappings:\n      - name: under\n"),
            ModelFile(Composition, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Cluster, [Cluster], contexts: ["T"], sub: true),
            ContextFile("T", Inner, [Inner, Composition]));

        result.Issues.ShouldBeEmpty();
        result.Repository.Contexts.Keys.ShouldBe(["C", "S", "T"]);
    }

    [Fact]
    public void GivenSubContextEnteringARootContextThatReachesACompositionDeeper_WhenLoading_ThenFatalContextRule()
    {
        const string Inner = "CLUSTER.inner";
        const string Deep = "CLUSTER.deep";
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Cluster, "- name: enter\n  slotContext: T\n"),
            ModelFile(Inner, $"- name: toDeep\n  slotArchetype: {Deep}\n"),
            ModelFile(Deep, $"- name: comp\n  slotArchetype: {Composition}\n"),
            ModelFile(Composition, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Cluster, [Cluster], contexts: ["T"], sub: true),
            ContextFile("T", Inner, [Inner, Deep, Composition]));

        result.Fatals().Select(f => f.Code).ShouldBe([FhirConnectIssueCodes.DependencyRejected, FhirConnectIssueCodes.ContextRule]);
        result.Issues[1].Message.ShouldContain($"{Cluster} -> context 'T' -> {Inner} -> {Deep} -> {Composition}");
        result.Repository.Contexts.Keys.ShouldBe(["T"]);
    }

    [Fact]
    public void GivenSubContextEnteringARootContextWhoseStartIsAComposition_WhenLoading_ThenFatalContextRule()
    {
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Cluster, "- name: enter\n  slotContext: T\n"),
            ModelFile(Composition, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Cluster, [Cluster], contexts: ["T"], sub: true),
            ContextFile("T", Composition, [Composition]));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.DependencyRejected, PathOf("C"), "/context/contexts/0"),
            (FhirConnectIssueCodes.ContextRule, PathOf(Cluster), "/mappings/0/slotContext"),
        ]);
    }

    [Fact]
    public void GivenSubContextWhoseStartIsACompositionModel_WhenLoading_ThenFatalContextRuleAtStart()
    {
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Composition, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Composition, [Composition], sub: true));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.DependencyRejected, PathOf("C"), "/context/contexts/0"),
            (FhirConnectIssueCodes.ContextRule, PathOf("S"), "/context/start"),
        ]);
    }

    [Fact]
    public void GivenSubContextWhoseModelsSlotEachOtherInACycle_WhenLoading_ThenTheWalkEndsAndTheContextResolves()
    {
        const string Other = "CLUSTER.other";
        var result = Load(
            ModelFile(Obs, "- name: slot\n  slotContext: S\n"),
            ModelFile(Cluster, $"- name: self\n  slotArchetype: {Cluster}\n- name: other\n  slotArchetype: {Other}\n"),
            ModelFile(Other, $"- name: back\n  slotArchetype: {Cluster}\n"),
            ContextFile("C", Obs, [Obs], contexts: ["S"]),
            ContextFile("S", Cluster, [Cluster, Other], sub: true));

        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRootContextWhoseStartSlotsAComposition_WhenLoading_ThenResolved()
    {
        var result = Load(
            ModelFile(Cluster, $"- name: comp\n  slotArchetype: {Composition}\n"),
            ModelFile(Composition, string.Empty),
            ContextFile("R", Cluster, [Cluster, Composition]));

        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenSubContextEnteredBySlotContext_WhenLoading_ThenParentExposesItAndOnlyTheRootIsFoundByTemplateId()
    {
        var result = Load(
            ModelFile(Obs, "- name: slot\n  with:\n    openehr: $composition/content\n  slotContext: S\n"),
            ModelFile(Cluster, string.Empty),
            ContextFile("C", Obs, [Obs], contexts: ["S"], templateId: "T"),
            ContextFile("S", Cluster, [Cluster], sub: true, templateId: "T"));

        result.Issues.ShouldBeEmpty();
        var parent = result.Repository.Contexts["C"];
        parent.TryResolveSlotContext("S", out var sub).ShouldBeTrue();
        sub.ShouldBeSameAs(result.Repository.Contexts["S"]);
        sub.Start.Name.ShouldBe(Cluster);
        parent.TryResolveSlotContext("C", out _).ShouldBeFalse();
        result.Repository.FindRootContextsByTemplateId("T").ShouldBe([parent]);
    }

    [Fact]
    public void GivenTwoModelsWithTheSameName_WhenLoading_ThenBothRejectedAsDuplicatesAndTheirContextIsRejected()
    {
        var first = ModelFile(Obs, string.Empty);
        var second = new FhirConnectSource("maps/copy.yml", first.Content);

        var result = Load(first, second, ContextFile("C", Obs, [Obs]));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.DuplicateName, PathOf(Obs), "/metadata/name"),
            (FhirConnectIssueCodes.DuplicateName, "maps/copy.yml", "/metadata/name"),
            (FhirConnectIssueCodes.DependencyRejected, PathOf("C"), "/context/archetypes/0"),
        ]);
        result.Issues[0].Message.ShouldContain("maps/copy.yml");
        result.Issues[1].Message.ShouldContain(PathOf(Obs));
        result.Repository.Models.ShouldBeEmpty();
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenModelAndExtensionWithTheSameName_WhenLoading_ThenBothRejectedAsDuplicates()
    {
        var result = Load(ModelFile(Obs, string.Empty), ModelFile(Cluster, string.Empty), ExtensionFile(Obs, Cluster, "- name: a\n  extension: add\n"));

        result.Fatals().Select(f => f.Code).ShouldBe([FhirConnectIssueCodes.DuplicateName, FhirConnectIssueCodes.DuplicateName]);
        result.Repository.Models.Keys.ShouldBe([Cluster]);
        result.Repository.Extensions.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTwoContextsWithTheSameName_WhenLoading_ThenNeitherIsExposed()
    {
        var first = ContextFile("C", Obs, [Obs]);

        var result = Load(ModelFile(Obs, string.Empty), first, new FhirConnectSource("maps/C2.yml", first.Content));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.DuplicateName, PathOf("C"), "/metadata/name"),
            (FhirConnectIssueCodes.DuplicateName, "maps/C2.yml", "/metadata/name"),
        ]);
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenContextDependingOnARejectedFile_WhenLoading_ThenNotExposedWhileAnUnrelatedContextResolves()
    {
        var result = Load(
            ModelFile(Obs, "- name: linked\n  link:\n    type: case\n"),
            ModelFile(Cluster, string.Empty),
            ContextFile("C", Obs, [Obs]),
            ContextFile("U", Cluster, [Cluster]));

        result.Fatals().ShouldBe([
            (FhirConnectIssueCodes.UnsupportedFeature, PathOf(Obs), "/mappings/0/link"),
            (FhirConnectIssueCodes.DependencyRejected, PathOf("C"), "/context/archetypes/0"),
        ]);
        result.Issues[1].Message.ShouldContain(PathOf(Obs));
        result.Repository.Contexts.Keys.ShouldBe(["U"]);
        result.Repository.Models.Keys.ShouldBe([Cluster]);
    }

    [Fact]
    public void GivenTwoRootContextsForOneTemplate_WhenGettingByTemplateId_ThenNoneChosenAndAmbiguityReported()
    {
        var result = Load(ModelFile(Obs, string.Empty), ContextFile("A", Obs, [Obs], templateId: "T"), ContextFile("B", Obs, [Obs], templateId: "T"));
        var repository = result.Repository;

        repository.FindRootContextsByTemplateId("T").Select(c => c.Name).ShouldBe(["A", "B"]);
        repository.TryGetRootContextByTemplateId("T", out var context, out var ambiguity).ShouldBeFalse();
        context.ShouldBeNull();
        var issue = ambiguity.ShouldNotBeNull();
        (issue.Severity, issue.Code, issue.File, issue.Pointer, issue.Line).ShouldBe(
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.AmbiguousTemplate, PathOf("A"), "/context/template/id", 13));
        issue.Message.ShouldContain("'A'");
        issue.Message.ShouldContain("'B'");
    }

    [Fact]
    public void GivenOneOrNoRootContextForATemplate_WhenGettingByTemplateId_ThenFoundOrNotWithoutAmbiguity()
    {
        var repository = Load(ModelFile(Obs, string.Empty), ContextFile("A", Obs, [Obs], templateId: "T")).Repository;

        repository.TryGetRootContextByTemplateId("T", out var found, out var noAmbiguity).ShouldBeTrue();
        (found.Name, noAmbiguity).ShouldBe(("A", null));
        repository.TryGetRootContextByTemplateId("other", out var missing, out var none).ShouldBeFalse();
        (missing, none).ShouldBe((null, null));
        repository.FindRootContextsByTemplateId("other").ShouldBeEmpty();
    }
}
