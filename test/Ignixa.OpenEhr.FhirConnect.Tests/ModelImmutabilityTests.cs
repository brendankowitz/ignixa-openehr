// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>The model's lists are snapshots: neither a cast nor the caller's original list can change a record.</summary>
public class ModelImmutabilityTests
{
    private static readonly SourceLocation Here = new("f.yml", 1, 1);
    private static readonly WithClause NoPaths = new(null, null, null);

    [Fact]
    public void GivenLoadedDocument_WhenCastingItsListsToMutableCollections_ThenMutationIsRejected()
    {
        var document = DocumentReading.ReadModel("""
              - name: m
                followedBy:
                  mappings:
                    - name: child
            """).Document.ShouldBeOfType<ModelDocument>();

        Should.Throw<NotSupportedException>(() => ((ICollection<Mapping>)document.Mappings).Clear());
        Should.Throw<NotSupportedException>(() => ((ICollection<Mapping>)document.Mappings[0].FollowedBy).Clear());
        document.Mappings[0].FollowedBy.Count.ShouldBe(1);
    }

    [Fact]
    public void GivenCallerOwnedLists_WhenTheCallerMutatesThem_ThenEveryRecordKeepsItsSnapshot()
    {
        var child = Mapping("child");
        var entry = new ManualEntry("p", "v");

        AssertSnapshot([child], list => new ReferenceMapping("Observation", list), r => r.Mappings, child);
        AssertSnapshot([child], list => Mapping("m") with { FollowedBy = list }, m => m.FollowedBy, child);
        AssertSnapshot(["a"], list => new HierarchySplit("event", null, list), s => s.Unique, "b");
        AssertSnapshot(["a"], list => new MappingCondition("$resource", list, ConditionOperator.OneOf, ["x"], false, Here), c => c.TargetAttributes, "b");
        AssertSnapshot(["a"], list => new MappingCondition("$resource", [], ConditionOperator.OneOf, list, false, Here), c => c.Criteria, "b");
        AssertSnapshot([entry], list => new ManualMapping("i", list, [], null, null, null, null, Here), m => m.Fhir, entry);
        AssertSnapshot([entry], list => new ManualMapping("i", [], list, null, null, null, null, Here), m => m.OpenEhr, entry);
        AssertSnapshot([child], list => new ModelDocument(FhirConnectDocumentKind.Model, "g", new MappingMetadata("n", "1"), Spec(), null, list, Here), d => d.Mappings, child);
        AssertSnapshot(["a"], list => Context(list, [], []), d => d.Archetypes, "b");
        AssertSnapshot(["a"], list => Context([], list, []), d => d.Extensions, "b");
        AssertSnapshot(["a"], list => Context([], [], list), d => d.Contexts, "b");
    }

    [Fact]
    public void GivenWithExpressionWithACallerList_WhenTheCallerMutatesIt_ThenTheCopyKeepsItsSnapshot()
    {
        var reference = new ReferenceMapping("Observation", []);
        var replacement = new List<Mapping> { Mapping("a") };

        var copy = reference with { Mappings = replacement };
        replacement.Clear();

        copy.Mappings.Count.ShouldBe(1);
    }

    private static void AssertSnapshot<TRecord, TItem>(List<TItem> source, Func<List<TItem>, TRecord> create, Func<TRecord, IReadOnlyList<TItem>> list, TItem extra)
    {
        var record = create(source);
        var count = list(record).Count;

        source.Add(extra);

        list(record).Count.ShouldBe(count);
        Should.Throw<NotSupportedException>(() => ((ICollection<TItem>)list(record)).Add(extra));
    }

    private static Mapping Mapping(string name) =>
        new(name, null, null, null, NoPaths, null, [], null, null, [], null, null, null, Here);

    private static MappingSpec Spec() => new("FHIR", "R4", null, null, null, null, null);

    private static ContextDocument Context(List<string> archetypes, List<string> extensions, List<string> contexts) =>
        new("g", new MappingMetadata("c", "1"), Spec(), ContextScope.Root, new ContextProfile(null, null), new ContextTemplate(null, null), archetypes, extensions, contexts, "a", Here);
}
