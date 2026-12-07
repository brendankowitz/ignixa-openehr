// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmValidatorTests
{
    [Fact]
    public void GivenMinimalValidComposition_WhenCheckMandatory_ThenNoIssues()
    {
        var composition = ValidComposition();

        RmValidator.CheckMandatory(composition).ShouldBeEmpty();
    }

    [Fact]
    public void GivenCompositionMissingLanguageAndComposer_WhenCheckMandatory_ThenReportsExactlyThosePaths()
    {
        var composition = ValidComposition();
        composition.Language = null;
        composition.Composer = null;

        var issues = RmValidator.CheckMandatory(composition);

        issues.Select(i => i.Path).ShouldBe(["/language", "/composer"]);
    }

    [Fact]
    public void GivenMissingLanguage_WhenCheckMandatory_ThenIssueNamesOwningTypeAndAttribute()
    {
        var composition = ValidComposition();
        composition.Language = null;

        var issue = RmValidator.CheckMandatory(composition).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue("/language", "COMPOSITION", "language", "Mandatory attribute 'language' of COMPOSITION is missing."));
    }

    [Fact]
    public void GivenObservationWithHistoryMissingOrigin_WhenCheckMandatory_ThenReportsNestedPath()
    {
        var composition = ValidComposition();
        var observation = ValidObservation();
        observation.Data!.Origin = null;
        composition.Content = [observation];

        var issues = RmValidator.CheckMandatory(composition);

        issues.Select(i => i.Path).ShouldBe(["/content[0]/data/origin"]);
    }

    [Fact]
    public void GivenSecondEventMissingTime_WhenCheckMandatory_ThenReportsPathWithEventIndexOne()
    {
        var composition = ValidComposition();
        var observation = ValidObservation();
        observation.Data!.Events!.Add(ValidPointEvent());
        observation.Data.Events[1].Time = null;
        composition.Content = [observation];

        var issues = RmValidator.CheckMandatory(composition);

        issues.Select(i => i.Path).ShouldBe(["/content[0]/data/events[1]/time"]);
    }

    [Fact]
    public void GivenItemTreeElementMissingName_WhenCheckMandatory_ThenReportsPathWithItemIndexOne()
    {
        var tree = new ItemTree
        {
            Name = Text("tree"),
            ArchetypeNodeId = "at0001",
            Items = [ValidElement(), new Element { ArchetypeNodeId = "at0003" }],
        };

        var issues = RmValidator.CheckMandatory(tree);

        issues.Select(i => i.Path).ShouldBe(["/items[1]/name"]);
    }

    [Fact]
    public void GivenMissingAttributeOnRoot_WhenCheckMandatory_ThenRootPathHasNoDoubleSlash()
    {
        var element = ValidElement();
        element.ArchetypeNodeId = null;

        RmValidator.CheckMandatory(element).Select(i => i.Path).ShouldBe(["/archetype_node_id"]);
    }

    [Fact]
    public void GivenEmptyClusterItems_WhenCheckMandatory_ThenReportsCardinalityLowerBoundViolation()
    {
        var cluster = new Cluster { Name = Text("cluster"), ArchetypeNodeId = "at0001", Items = [] };

        var issue = RmValidator.CheckMandatory(cluster).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue("/items", "CLUSTER", "items", "Attribute 'items' of CLUSTER has 0 elements; at least 1 required.") { Rule = RmValidationRules.Cardinality });
    }

    [Fact]
    public void GivenClusterWithOneItem_WhenCheckMandatory_ThenNoIssues()
    {
        var cluster = new Cluster { Name = Text("cluster"), ArchetypeNodeId = "at0001", Items = [ValidElement()] };

        RmValidator.CheckMandatory(cluster).ShouldBeEmpty();
    }

    [Fact]
    public void GivenNullClusterItems_WhenCheckMandatory_ThenReportsMissingNotCardinality()
    {
        var cluster = new Cluster { Name = Text("cluster"), ArchetypeNodeId = "at0001", Items = null };

        var issue = RmValidator.CheckMandatory(cluster).ShouldHaveSingleItem();

        issue.Message.ShouldBe("Mandatory attribute 'items' of CLUSTER is missing.");
    }

    [Fact]
    public void GivenDictionaryContainer_WhenCheckMandatory_ThenRecursesIntoValuesWithKeyedPath()
    {
        var description = new ResourceDescription
        {
            OriginalAuthor = [],
            LifecycleState = "published",
            Details = new Dictionary<string, ResourceDescriptionItem> { ["en"] = new() },
        };

        var issues = RmValidator.CheckMandatory(description);

        issues.Select(i => i.Path).ShouldBe(["/parent_resource", "/details[en]/language", "/details[en]/purpose"]);
    }

    [Fact]
    public void GivenClusterItemsHoldingOnlyNull_WhenCheckMandatory_ThenNullElementIsReportedAndDoesNotSatisfyTheLowerBound()
    {
        var cluster = new Cluster { Name = Text("cluster"), ArchetypeNodeId = "at0001", Items = [null!] };

        var issues = RmValidator.CheckMandatory(cluster);

        issues.Select(i => $"{i.Path}|{i.RmTypeName}|{i.AttributeName}|{i.Message}").ShouldBe(
        [
            "/items|CLUSTER|items|Attribute 'items' of CLUSTER has 0 elements; at least 1 required.",
            "/items[0]|CLUSTER|items|Element of 'items' of CLUSTER is null.",
        ]);
    }

    [Fact]
    public void GivenNullBetweenListElements_WhenCheckMandatory_ThenItIsReportedInIndexOrderAmongSiblingIssues()
    {
        var tree = new ItemTree
        {
            Name = Text("t"),
            ArchetypeNodeId = "at0001",
            Items = [new Element { ArchetypeNodeId = "at0002" }, null!, new Element { ArchetypeNodeId = "at0003" }],
        };

        RmValidator.CheckMandatory(tree).Select(i => i.Path).ShouldBe(["/items[0]/name", "/items[1]", "/items[2]/name"]);
    }

    [Fact]
    public void GivenDictionaryWithNullRmValue_WhenCheckMandatory_ThenItIsReportedAtTheKeyedPath()
    {
        var description = new ResourceDescription
        {
            OriginalAuthor = [],
            LifecycleState = "published",
            ParentResource = null,
            Details = new Dictionary<string, ResourceDescriptionItem> { ["en"] = null! },
        };

        var issues = RmValidator.CheckMandatory(description);

        issues.Select(i => $"{i.Path}|{i.Message}").ShouldBe(
        [
            "/parent_resource|Mandatory attribute 'parent_resource' of RESOURCE_DESCRIPTION is missing.",
            "/details[en]|Element of 'details' of RESOURCE_DESCRIPTION is null.",
        ]);
    }

    [Fact]
    public void GivenStringListHoldingOnlyNull_WhenCheckMandatory_ThenNullElementIsReportedAndDoesNotSatisfyTheLowerBound()
    {
        var message = new AddressedMessage { Addressees = [null!] };

        var issues = RmValidator.CheckMandatory(message).Where(i => i.AttributeName == "addressees");

        issues.Select(i => $"{i.Path}|{i.Message}").ShouldBe(
        [
            "/addressees|Attribute 'addressees' of ADDRESSED_MESSAGE has 0 elements; at least 1 required.",
            "/addressees[0]|Element of 'addressees' of ADDRESSED_MESSAGE is null.",
        ]);
    }

    [Fact]
    public void GivenStringDictionaryWithNullValue_WhenCheckMandatory_ThenItIsReportedAtTheKeyedPath()
    {
        var description = new ResourceDescription
        {
            OriginalAuthor = new Dictionary<string, string> { ["name"] = "A. Author", ["email"] = null! },
            LifecycleState = "published",
            Details = [],
        };

        var issues = RmValidator.CheckMandatory(description).Where(i => i.AttributeName == "original_author");

        issues.Select(i => $"{i.Path}|{i.Message}").ShouldBe(
            ["/original_author[email]|Element of 'original_author' of RESOURCE_DESCRIPTION is null."]);
    }

    [Fact]
    public void GivenCycleInGraph_WhenCheckMandatory_ThenTerminatesAndReportsEachMissingOnce()
    {
        var parent = new Cluster { Name = Text("c"), ArchetypeNodeId = "at0001" };
        var child = new Cluster { ArchetypeNodeId = "at0002", Items = [parent] };
        parent.Items = [child];

        var issues = RmValidator.CheckMandatory(parent);

        issues.Select(i => i.Path).ShouldBe(["/items[0]/name"]);
    }

    [Fact]
    public void GivenSameInstanceSharedTwice_WhenCheckMandatory_ThenReportsOnceUnderFirstPath()
    {
        var shared = new Element { ArchetypeNodeId = "at0009" };
        var tree = new ItemTree { Name = Text("t"), ArchetypeNodeId = "at0001", Items = [shared, shared] };

        RmValidator.CheckMandatory(tree).Select(i => i.Path).ShouldBe(["/items[0]/name"]);
    }

    [Fact]
    public void GivenChainWhereEachNodeReferencesSameChildTwice_WhenCheckMandatory_ThenValidatesEachNodeOnce()
    {
        // Without a global visited set this graph has 2^20 root-to-leaf paths.
        var node = new Cluster { Name = Text("leaf"), ArchetypeNodeId = "at0000", Items = [new Element { ArchetypeNodeId = "at0001" }] };
        for (var level = 0; level < 20; level++)
        {
            node = new Cluster { Name = Text("n"), ArchetypeNodeId = "at0002", Items = [node, node] };
        }

        var issues = RmValidator.CheckMandatory(node);

        issues.Select(i => i.Path).ShouldBe([string.Concat(Enumerable.Repeat("/items[0]", 20)) + "/items[0]/name"]);
    }

    [Fact]
    public void GivenTwentyThousandLevelAcyclicChain_WhenCheckMandatory_ThenCompletesAndReportsTheDeepIssue()
    {
        const int depth = 20_000;
        object node = new Element { ArchetypeNodeId = "at0001" };
        for (var level = 0; level < depth; level++)
        {
            node = new Cluster { Name = Text("n"), ArchetypeNodeId = "at0002", Items = [(Item)node] };
        }

        var issue = RmValidator.CheckMandatory(node).ShouldHaveSingleItem();

        issue.Path.ShouldBe(string.Concat(Enumerable.Repeat("/items[0]", depth)) + "/name");
        issue.RmTypeName.ShouldBe("ELEMENT");
    }

    [Fact]
    public void GivenMultimediaWithLargeBinaryData_WhenCheckMandatory_ThenDoesNotEnumerateBinaryAndStillReportsSiblings()
    {
        var multimedia = new DvMultimedia { Data = new byte[5_000_000] };
        RmValidator.CheckMandatory(multimedia);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var issues = RmValidator.CheckMandatory(multimedia);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        issues.Select(i => i.Path).ShouldBe(["/media_type"]);
        allocated.ShouldBeLessThan(1_000_000);
    }

    [Fact]
    public void GivenRegistry_WhenListingContainerElementTypesOutsideTheRm_ThenOnlyPrimitivesAreSkipped()
    {
        var nonRmElementTypes = RmTypeRegistry.All
            .SelectMany(t => t.Attributes)
            .Where(a => a.IsContainer && !RmTypeRegistry.TryGet(a.RmTypeName, out _))
            .Select(a => a.RmTypeName)
            .Distinct()
            .Order()
            .ToList();

        nonRmElementTypes.ShouldBe(["Octet", "String"]);
    }

    [Fact]
    public void GivenMandatoryValueTypeAttribute_WhenCheckMandatory_ThenNeverReported()
    {
        var count = new DvCount();

        RmValidator.CheckMandatory(count).ShouldBeEmpty();
    }

    [Fact]
    public void GivenNull_WhenCheckMandatory_ThenThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => RmValidator.CheckMandatory(null!));
    }

    [Fact]
    public void GivenUnregisteredRootType_WhenCheckMandatory_ThenThrowsArgumentException()
    {
        Should.Throw<ArgumentException>(() => RmValidator.CheckMandatory("not an RM object"));
    }

    private static DvText Text(string value) => new() { Value = value };

    private static CodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    private static DvDateTime Time(string value) => new() { Value = value };

    private static Composition ValidComposition() => new()
    {
        Name = Text("Encounter"),
        ArchetypeNodeId = "openEHR-EHR-COMPOSITION.encounter.v1",
        Language = Code("ISO_639-1", "en"),
        Territory = Code("ISO_3166-1", "US"),
        Category = new DvCodedText { Value = "event", DefiningCode = Code("openehr", "433") },
        Composer = new PartySelf(),
    };

    private static Element ValidElement() => new() { Name = Text("element"), ArchetypeNodeId = "at0002" };

    private static PointEvent<ItemStructure> ValidPointEvent() => new()
    {
        Name = Text("event"),
        ArchetypeNodeId = "at0003",
        Time = Time("2026-12-03T10:00:00Z"),
        Data = new ItemTree { Name = Text("tree"), ArchetypeNodeId = "at0004" },
    };

    private static Observation ValidObservation() => new()
    {
        Name = Text("observation"),
        ArchetypeNodeId = "openEHR-EHR-OBSERVATION.test.v1",
        Language = Code("ISO_639-1", "en"),
        Encoding = Code("IANA_character-sets", "UTF-8"),
        Subject = new PartySelf(),
        Data = new History<ItemStructure>
        {
            Name = Text("history"),
            ArchetypeNodeId = "at0005",
            Origin = Time("2026-12-03T10:00:00Z"),
            Events = [ValidPointEvent()],
        },
    };
}
