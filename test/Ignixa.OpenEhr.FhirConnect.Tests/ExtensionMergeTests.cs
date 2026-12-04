// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;
using static Ignixa.OpenEhr.FhirConnect.Tests.MappingFiles;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>How a context merges its extensions (add, append, overwrite) into the models it lists.</summary>
public class ExtensionMergeTests
{
    private const string ModelName = "OBSERVATION.m";
    private const string ContextName = "C";

    // Tree: top; parent{child{leaf}, unique}; ref->reference{inRef}; other{child}. 'child' is ambiguous as a bare name.
    private const string BaseMappings = """
        - name: top
          with:
            fhir: $resource.a
        - name: parent
          with:
            fhir: $resource.b
          followedBy:
            mappings:
              - name: child
                with:
                  fhir: c
                followedBy:
                  mappings:
                    - name: leaf
              - name: unique
                with:
                  fhir: u
        - name: ref
          with:
            fhir: $resource.r
            openehr: $reference
          reference:
            resourceType: Observation
            mappings:
              - name: inRef
                with:
                  fhir: $fhirRoot
        - name: other
          followedBy:
            mappings:
              - name: child
        """;

    [Fact]
    public void GivenAddExtension_WhenLoading_ThenMappingAppendedAtTheEndWithoutMarkerAndWithItsOwnLocation()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: added
              extension: add
              with:
                fhir: $resource.x
            """));

        var model = Effective(result);
        Names(model.Mappings).ShouldBe(["top", "parent", "ref", "other", "added"]);
        var added = model.Mappings[^1];
        (added.Extension, added.With.Fhir, added.Location).ShouldBe((null, "$resource.x", new SourceLocation(PathOf("E"), 11, 3)));
        model.AppliedExtensions.ShouldBe(["E"]);
    }

    [Fact]
    public void GivenAppendToBareNestedName_WhenLoading_ThenFollowedByAppendedToTheUniqueTarget()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: appendLeaf
              extension: append
              appendTo: unique
              followedBy:
                mappings:
                  - name: more
                  - name: evenMore
            """));

        var parent = Effective(result).Mappings[1];
        var unique = parent.FollowedBy[1];
        Names(unique.FollowedBy).ShouldBe(["more", "evenMore"]);
        unique.With.Fhir.ShouldBe("u");
        unique.Location.File.ShouldBe(PathOf(ModelName));
        unique.FollowedBy[0].Location.File.ShouldBe(PathOf("E"));
    }

    [Fact]
    public void GivenAppendToDottedPath_WhenLoading_ThenAppendedAfterTheExistingFollowedBy()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: appendChild
              extension: append
              appendTo: parent.child
              followedBy:
                mappings:
                  - name: more
            """));

        var child = Effective(result).Mappings[1].FollowedBy[0];
        Names(child.FollowedBy).ShouldBe(["leaf", "more"]);
        Names(Effective(result).Mappings[3].FollowedBy[0].FollowedBy).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAppendToDottedPathThroughReference_WhenLoading_ThenAppendedInsideTheReferenceMappings()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: appendInRef
              extension: append
              appendTo: ref.inRef
              followedBy:
                mappings:
                  - name: more
            """));

        Names(Effective(result).Mappings[2].Reference.ShouldNotBeNull().Mappings[0].FollowedBy).ShouldBe(["more"]);
    }

    [Fact]
    public void GivenOverwriteOfTopLevelMapping_WhenLoading_ThenReplacedInPlace()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: parent
              extension: overwrite
              with:
                fhir: $resource.replaced
            """));

        var model = Effective(result);
        Names(model.Mappings).ShouldBe(["top", "parent", "ref", "other"]);
        var parent = model.Mappings[1];
        (parent.Extension, parent.With.Fhir, parent.FollowedBy.Count, parent.Location.File).ShouldBe((null, "$resource.replaced", 0, PathOf("E")));
    }

    [Fact]
    public void GivenOverwriteOfBareNestedUniqueName_WhenLoading_ThenReplacedInPlace()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: leaf
              extension: overwrite
              with:
                fhir: replacedLeaf
            """));

        var leaf = Effective(result).Mappings[1].FollowedBy[0].FollowedBy.ShouldHaveSingleItem();
        (leaf.Name, leaf.With.Fhir).ShouldBe(("leaf", "replacedLeaf"));
    }

    [Fact]
    public void GivenOverwriteByDottedName_WhenLoading_ThenTargetReplacedAndKeepsItsOwnName()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: other.child
              extension: overwrite
              with:
                fhir: replacedChild
            """));

        var model = Effective(result);
        var child = model.Mappings[3].FollowedBy.ShouldHaveSingleItem();
        (child.Name, child.With.Fhir).ShouldBe(("child", "replacedChild"));
        model.Mappings[1].FollowedBy[0].With.Fhir.ShouldBe("c");
    }

    [Fact]
    public void GivenMappingNamedWithADot_WhenOverwritingThatName_ThenTheExactNameWinsOverTheDottedPath()
    {
        var model = ModelFile(ModelName, BaseMappings + "\n- name: parent.child\n  with:\n    fhir: literal\n");
        var extension = ExtensionFile("E", ModelName, """
            - name: parent.child
              extension: overwrite
              with:
                fhir: replacedLiteral
            """);

        var result = Load(model, extension, ContextFile(ContextName, ModelName, [ModelName], ["E"]));

        result.Issues.ShouldBeEmpty();
        var mappings = Effective(result).Mappings;
        mappings[^1].With.Fhir.ShouldBe("replacedLiteral");
        mappings[1].FollowedBy[0].With.Fhir.ShouldBe("c");
    }

    [Fact]
    public void GivenBareNameAtTopLevelAndNested_WhenOverwriting_ThenTheTopLevelMappingIsChosen()
    {
        // EEHRxF overwrites eventTime, which laboratory_test_result.v1 has at the top level and under eventParent.
        var model = ModelFile(ModelName, """
            - name: eventParent
              followedBy:
                mappings:
                  - name: eventTime
                    with:
                      fhir: nested
            - name: eventTime
              with:
                fhir: top
            """);
        var extension = ExtensionFile("E", ModelName, "- name: eventTime\n  extension: overwrite\n  with:\n    fhir: replaced\n");

        var result = Load(model, extension, ContextFile(ContextName, ModelName, [ModelName], ["E"]));

        result.Issues.ShouldBeEmpty();
        var mappings = Effective(result).Mappings;
        mappings[1].With.Fhir.ShouldBe("replaced");
        mappings[0].FollowedBy[0].With.Fhir.ShouldBe("nested");
    }

    [Fact]
    public void GivenBareNameAtTopLevelAndNested_WhenAppending_ThenTheTopLevelMappingIsChosen()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: appendTop
              extension: append
              appendTo: child
              followedBy:
                mappings:
                  - name: more
            """), extraTopLevel: "- name: child\n");

        var mappings = Effective(result).Mappings;
        Names(mappings[^1].FollowedBy).ShouldBe(["more"]);
        Names(mappings[1].FollowedBy[0].FollowedBy).ShouldBe(["leaf"]);
    }

    [Fact]
    public void GivenBareNameOnTwoTopLevelMappings_WhenOverwriting_ThenFatalAmbiguous()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, "- name: top\n  extension: overwrite\n"), extraTopLevel: "- name: top\n");

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ExtensionMerge, PathOf("E"), "/mappings/0/name")]);
        result.Issues[0].Message.ShouldContain("top, top");
    }

    [Fact]
    public void GivenBareNameMatchingSeveralMappings_WhenLoading_ThenFatalExtensionMergeListingCandidatesAndContextNotExposed()
    {
        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: child
              extension: overwrite
              with:
                fhir: x
            """));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.File, issue.Pointer, issue.Line).ShouldBe(
            (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.ExtensionMerge, PathOf("E"), "/mappings/0/name", 11));
        issue.Message.ShouldContain("parent.child");
        issue.Message.ShouldContain("other.child");
        issue.Message.ShouldContain(ContextName);
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("append", "appendTo: missing\n  followedBy:\n    mappings:\n      - name: more", "/mappings/0/appendTo")]
    [InlineData("append", "appendTo: parent.missing\n  followedBy:\n    mappings:\n      - name: more", "/mappings/0/appendTo")]
    [InlineData("append", "appendTo: leaf.parent\n  followedBy:\n    mappings:\n      - name: more", "/mappings/0/appendTo")]
    [InlineData("overwrite", "with:\n    fhir: x", "/mappings/0/name")]
    public void GivenTargetThatDoesNotExist_WhenLoading_ThenFatalExtensionMerge(string method, string body, string targetKey)
    {
        var result = LoadWith(ExtensionFile("E", ModelName, $"- name: missing\n  extension: {method}\n  {body}\n"));

        result.Fatals().ShouldBe([(FhirConnectIssueCodes.ExtensionMerge, PathOf("E"), targetKey)]);
        result.Repository.Contexts.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTwoExtensions_WhenLoading_ThenAppliedInTheContextOrderNotTheFileOrder()
    {
        var first = ExtensionFile("E1", ModelName, "- name: fromE1\n  extension: add\n");
        var second = ExtensionFile("E2", ModelName, "- name: fromE2\n  extension: add\n");

        var result = Load(ModelFile(ModelName, BaseMappings), first, second, ContextFile(ContextName, ModelName, [ModelName], ["E2", "E1"]));

        result.Issues.ShouldBeEmpty();
        var model = Effective(result);
        Names(model.Mappings)[^2..].ShouldBe(["fromE2", "fromE1"]);
        model.AppliedExtensions.ShouldBe(["E2", "E1"]);
    }

    [Fact]
    public void GivenLaterExtensionTargetingAnEarlierAddition_WhenLoading_ThenItSeesTheEarlierResult()
    {
        var adds = ExtensionFile("E1", ModelName, "- name: added\n  extension: add\n  with:\n    fhir: one\n");
        var overwrites = ExtensionFile("E2", ModelName, "- name: added\n  extension: overwrite\n  with:\n    fhir: two\n");

        var inOrder = Load(ModelFile(ModelName, BaseMappings), adds, overwrites, ContextFile(ContextName, ModelName, [ModelName], ["E1", "E2"]));
        var reversed = Load(ModelFile(ModelName, BaseMappings), adds, overwrites, ContextFile(ContextName, ModelName, [ModelName], ["E2", "E1"]));

        inOrder.Issues.ShouldBeEmpty();
        Effective(inOrder).Mappings[^1].With.Fhir.ShouldBe("two");
        reversed.Fatals().ShouldBe([(FhirConnectIssueCodes.ExtensionMerge, PathOf("E2"), "/mappings/0/name")]);
    }

    [Fact]
    public void GivenOverwriteThatBringsNewChildren_WhenALaterExtensionTargetsThem_ThenTheNewChildrenAreFoundAndTheReplacedOnesAreGone()
    {
        var overwrite = ExtensionFile("E1", ModelName, "- name: parent\n  extension: overwrite\n  followedBy:\n    mappings:\n      - name: fresh\n");
        var appendToFresh = ExtensionFile("E2", ModelName, "- name: a\n  extension: append\n  appendTo: fresh\n  followedBy:\n    mappings:\n      - name: more\n");
        var appendToReplaced = ExtensionFile("E3", ModelName, "- name: b\n  extension: append\n  appendTo: unique\n  followedBy:\n    mappings:\n      - name: more\n");

        var found = Load(ModelFile(ModelName, BaseMappings), overwrite, appendToFresh, ContextFile(ContextName, ModelName, [ModelName], ["E1", "E2"]));
        var gone = Load(ModelFile(ModelName, BaseMappings), overwrite, appendToReplaced, ContextFile(ContextName, ModelName, [ModelName], ["E1", "E3"]));

        found.Issues.ShouldBeEmpty();
        Names(Effective(found).Mappings[1].FollowedBy.ShouldHaveSingleItem().FollowedBy).ShouldBe(["more"]);
        gone.Fatals().ShouldBe([(FhirConnectIssueCodes.ExtensionMerge, PathOf("E3"), "/mappings/0/appendTo")]);
    }

    [Fact]
    public void GivenExtendedModel_WhenLoading_ThenTheModelDocumentIsNotChanged()
    {
        var standalone = FhirConnectRepository.Load([ModelFile(ModelName, BaseMappings)]).Repository.Models[ModelName];

        var result = LoadWith(ExtensionFile("E", ModelName, """
            - name: added
              extension: add
            - name: leaf
              extension: overwrite
              with:
                fhir: replaced
            - name: unique
              extension: append
              appendTo: unique
              followedBy:
                mappings:
                  - name: more
            """));

        result.Issues.ShouldBeEmpty();
        var document = result.Repository.Models[ModelName];
        document.ShouldBeSameAs(Effective(result).Base);
        Names(document.Mappings).ShouldBe(Names(standalone.Mappings));
        document.Mappings[1].FollowedBy[0].FollowedBy[0].With.Fhir.ShouldBeNull();
        document.Mappings[1].FollowedBy[1].FollowedBy.ShouldBeEmpty();
    }

    [Fact]
    public void GivenModelWithoutExtensionsInTheContext_WhenLoading_ThenItsMappingsAreSharedAsIs()
    {
        var result = Load(
            ModelFile(ModelName, BaseMappings),
            ModelFile("CLUSTER.n", "- name: n\n"),
            ContextFile(ContextName, ModelName, [ModelName, "CLUSTER.n"]));

        result.Issues.ShouldBeEmpty();
        var effective = result.Repository.Contexts[ContextName].Models["CLUSTER.n"];
        effective.Mappings.ShouldBeSameAs(result.Repository.Models["CLUSTER.n"].Mappings);
        effective.AppliedExtensions.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTwoContextsExtendingTheSameModelDifferently_WhenLoading_ThenEachSeesOnlyItsOwnExtensions()
    {
        var result = Load(
            ModelFile(ModelName, BaseMappings),
            ExtensionFile("E1", ModelName, "- name: fromE1\n  extension: add\n"),
            ExtensionFile("E2", ModelName, "- name: top\n  extension: overwrite\n  with:\n    fhir: fromE2\n"),
            ContextFile("C1", ModelName, [ModelName], ["E1"]),
            ContextFile("C2", ModelName, [ModelName], ["E2"]));

        result.Issues.ShouldBeEmpty();
        var c1 = result.Repository.Contexts["C1"].Models[ModelName];
        var c2 = result.Repository.Contexts["C2"].Models[ModelName];
        Names(c1.Mappings).ShouldBe(["top", "parent", "ref", "other", "fromE1"]);
        c1.Mappings[0].With.Fhir.ShouldBe("$resource.a");
        Names(c2.Mappings).ShouldBe(["top", "parent", "ref", "other"]);
        c2.Mappings[0].With.Fhir.ShouldBe("fromE2");
    }

    private static FhirConnectLoadResult LoadWith(FhirConnectSource extension, string extraTopLevel = "") =>
        Load(ModelFile(ModelName, BaseMappings + "\n" + extraTopLevel), extension, ContextFile(ContextName, ModelName, [ModelName], ["E"]));

    private static EffectiveModel Effective(FhirConnectLoadResult result)
    {
        result.Repository.Contexts.ShouldContainKey(ContextName);
        return result.Repository.Contexts[ContextName].Models[ModelName];
    }

    private static string[] Names(IReadOnlyList<Mapping> mappings) => [.. mappings.Select(m => m.Name)];
}
