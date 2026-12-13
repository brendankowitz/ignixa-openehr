// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Occurrence handles: reuse, new occurrences, singleton protection and lazy materialization.</summary>
public class FhirTargetWriterOccurrenceTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenReservedComponent_WhenImportingAnotherComponent_ThenBothKeepTheirOwnContent(bool writeFirst)
    {
        var writer = _session.Create("Observation");
        var reserved = _session.Resolve(writer, writer.Root, "component", createNew: true);
        if (writeFirst)
        {
            _session.Write(writer, reserved, "value.ofType(string)", "manual");
        }

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"component":[{"code":{"text":"imported"}}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, reserved, "value.ofType(string)", "manual");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"text":"imported"}},{"valueString":"manual"}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenReservedSingleton_WhenImportingItsAncestor_ThenConflictRollsBackOtherKeysAndPreservesTheHandle()
    {
        var writer = _session.Create("Observation");
        var reserved = _session.Resolve(writer, writer.Root, "component.code", createNew: true);

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"status":"final","component":[{"code":{"text":"imported"}}]}""")!, null).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
        _session.Write(writer, reserved, "text", "reserved");
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"text":"reserved"}}]}""");
    }

    [Fact]
    public void GivenTwoReservedCodings_WhenImportingThroughAPendingParent_ThenNeitherAliasesTheImportedCoding()
    {
        var writer = _session.Create("Observation");
        var first = _session.Resolve(writer, writer.Root, "code.coding", createNew: true);
        var second = _session.Resolve(writer, writer.Root, "code.coding", createNew: true);

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"code":{"coding":[{"code":"imported"}]}}""")!, null).ShouldBeTrue();
        _session.Write(writer, first, "display", "first");
        _session.Write(writer, second, "display", "second");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"coding":[{"code":"imported"},{"display":"first"},{"display":"second"}]}}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("type.coding")]
    [InlineData("type.coding.where(display='test')")]
    public void GivenOverlappingIdentifiers_WhenImported_ThenTheirCompatiblePendingCodingsAreOneOccurrence(string childPath)
    {
        var writer = _session.Create("Observation");
        var first = _session.Resolve(writer, writer.Root, $"identifier.where(system='urn:a').{childPath}");
        var second = _session.Resolve(writer, writer.Root, $"identifier.where(value='A').{childPath}");

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"identifier":[{"system":"urn:a","value":"A","type":{"text":"kept"}}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, first, "system", "urn:codes");
        _session.Write(writer, second, "code", "one");

        var coding = writer.Build().ShouldNotBeNull()["identifier"]![0]!["type"]!["coding"]!.AsArray().ShouldHaveSingleItem();
        coding!["system"]!.GetValue<string>().ShouldBe("urn:codes");
        coding["code"]!.GetValue<string>().ShouldBe("one");
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenDisjointPendingCodingSelectors_WhenTheirIdentifiersBindToOneImport_ThenBothHandlesKeepTheirOwnCoding(bool reverse)
    {
        var writer = _session.Create("Observation");
        const string PathA = "identifier.where(system='urn:id').type.coding.where(system='urn:a')";
        const string PathB = "identifier.where(value='A').type.coding.where(system='urn:b')";
        var first = _session.Resolve(writer, writer.Root, reverse ? PathB : PathA);
        var second = _session.Resolve(writer, writer.Root, reverse ? PathA : PathB);

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"identifier":[{"system":"urn:id","value":"A"}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, reverse ? second : first, "code", "one");
        _session.Write(writer, reverse ? first : second, "code", "two");

        var identifier = writer.Build().ShouldNotBeNull()["identifier"]!.AsArray().ShouldHaveSingleItem();
        var codings = identifier!["type"]!["coding"]!.AsArray();
        codings.OrderBy(item => item!["system"]!.GetValue<string>(), StringComparer.Ordinal)
            .Select(item => (item!["system"]!.GetValue<string>(), item["code"]!.GetValue<string>()))
            .ShouldBe([("urn:a", "one"), ("urn:b", "two")]);
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenOverlappingParentsWithDifferentPendingCodingFilters_WhenImportDoesNotIdentifyACoding_ThenItIsRefusedAtomically(bool includeDisjointPeer)
    {
        var writer = _session.Create("Observation");
        var first = _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a').type.coding.where(system='urn:b')");
        if (includeDisjointPeer)
        {
            _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a').type.coding.where(code='y')");
        }

        var second = _session.Resolve(writer, writer.Root, "identifier.where(value='A').type.coding.where(code='x')");

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"status":"final","identifier":[{"system":"urn:a","value":"A"}]}""")!, null).ShouldBeFalse();
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);

        _session.Write(writer, first, "display", "first");
        _session.Write(writer, second, "display", "second");
        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","identifier":[
              {"type":{"coding":[{"system":"urn:b","display":"first"}]},"system":"urn:a"},
              {"type":{"coding":[{"code":"x","display":"second"}]},"value":"A"}]}
            """);
    }

    [Fact]
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Seeded schedules must be reproducible; they generate no secrets.")]
    public void GivenInterleavedReservationsSelectorsImportsAndWrites_WhenBuilt_ThenEverySourceHasExactlyItsOwnCoding()
    {
        // A schedule can resolve each source at any time, but must resolve it before writing it.
        // Re-imports are idempotent even if a reservation has been populated between imports.
        for (var seed = 0; seed < 100; seed++)
        {
            var random = new Random(seed);
            var writer = _session.Create("Observation");
            var concept = _session.Resolve(writer, writer.Root, "code");
            string[] labels = ["one", "two", "three"];
            List<Action> ready = [];
            foreach (var label in labels)
            {
                ready.Add(() =>
                {
                    var handle = _session.Resolve(writer, concept, "coding", createNew: true);
                    ready.Add(() => _session.Write(writer, handle, "display", label));
                });
            }

            var imported = JsonNode.Parse("""{"coding":[{"code":"imported"}]}""")!;
            ready.Add(() => writer.SetValue(concept, "CodeableConcept", imported, null).ShouldBeTrue($"seed {seed}"));
            ready.Add(() => writer.SetValue(concept, "CodeableConcept", imported, null).ShouldBeTrue($"seed {seed}"));
            ScheduleFilteredCodings(writer, ready, random, seed);
            while (ready.Count > 0)
            {
                var index = random.Next(ready.Count);
                var action = ready[index];
                ready.RemoveAt(index);
                action();
            }

            var resource = writer.Build().ShouldNotBeNull();
            var items = resource["code"]!["coding"]!.AsArray();
            items[0]!.AsObject().ShouldBeJson("""{"code":"imported"}""");
            items.Skip(1).Select(item => item!["display"]!.GetValue<string>()).Order(StringComparer.Ordinal)
                .ShouldBe(labels.Order(StringComparer.Ordinal), $"seed {seed}");
            var identifier = resource["identifier"]!.AsArray().ShouldHaveSingleItem();
            var codings = identifier!["type"]!["coding"]!.AsArray().OrderBy(item => item!["system"]!.GetValue<string>(), StringComparer.Ordinal).ToArray();
            codings.Length.ShouldBe(2, $"seed {seed}");
            codings[0]!.ShouldBeJson("""{"system":"urn:a","code":"one","display":"first"}""");
            codings[1]!.ShouldBeJson("""{"system":"urn:b","code":"two"}""");
            _session.Issues.ShouldBeEmpty();
        }
    }

    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Seeded schedules must be reproducible; they generate no secrets.")]
    private void ScheduleFilteredCodings(FhirTargetWriter writer, List<Action> ready, Random random, int seed)
    {
        (string ParentFilter, string System, string Field, string Value)[] sources =
        [
            ("system='urn:id'", "urn:a", "code", "one"),
            ("value='A'", "urn:a", "display", "first"),
            ("value='A'", "urn:b", "code", "two"),
        ];
        random.Shuffle(sources);
        List<Action> writes = [];
        foreach (var (parentFilter, system, field, value) in sources)
        {
            var path = $"identifier.where({parentFilter}).type.coding.where(system='{system}')";
            // Resolve either before the parent import or at the write. Only pending parents may bind to the import.
            var early = random.Next(2) == 0 ? _session.Resolve(writer, writer.Root, path) : null;
            writes.Add(() => _session.Write(writer, early ?? _session.Resolve(writer, writer.Root, path), field, value));
        }

        ready.Add(() =>
        {
            writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"identifier":[{"system":"urn:id","value":"A"}]}""")!, null).ShouldBeTrue($"seed {seed}");
            ready.AddRange(writes);
        });
    }

    [Fact]
    public void GivenSameParentHandle_WhenResolvingSiblingsWithoutNewOccurrence_ThenTheyShareOneElement()
    {
        var writer = _session.Create("Observation");
        var component = _session.Resolve(writer, writer.Root, "component", createNew: true);

        _session.Write(writer, component, "code.coding.system", "http://loinc.org");
        _session.Write(writer, component, "code.coding.code", "8480-6");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]}}]}""");
    }

    [Fact]
    public void GivenCollection_WhenResolvingWithNewOccurrence_ThenEachCallAppendsAnItem()
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, _session.Resolve(writer, writer.Root, "component", createNew: true), "code.text", "systolic");
        _session.Write(writer, _session.Resolve(writer, writer.Root, "component", createNew: true), "code.text", "diastolic");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"text":"systolic"}},{"code":{"text":"diastolic"}}]}""");
    }

    [Fact]
    public void GivenMultiStepPath_WhenResolvingWithNewOccurrence_ThenOnlyTheLastStepIsNew()
    {
        var writer = _session.Create("Observation");

        writer.SetPrimitive(_session.Resolve(writer, writer.Root, "code.coding.code", createNew: true), "a").ShouldBeTrue();
        writer.SetPrimitive(_session.Resolve(writer, writer.Root, "code.coding", createNew: true), "b").ShouldBeFalse();
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        _session.Issues.Clear();
        _session.Write(writer, _session.Resolve(writer, writer.Root, "code.coding", createNew: true), "code", "b");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"coding":[{"code":"a"},{"code":"b"}]}}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPopulatedSingleton_WhenResolvingWithNewOccurrence_ThenConflictIssueAndNoHandle()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "code.text", "BP");

        writer.Resolve(writer.Root, "code", true, WriterSession.Origin).ShouldBeNull();

        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirConflict, "Observation.code"));
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"text":"BP"}}""");
    }

    [Fact]
    public void GivenTwoNewOccurrencesOfASingleton_WhenBothAreWritten_ThenTheSecondIsRefused()
    {
        var writer = _session.Create("Observation");
        var first = _session.Resolve(writer, writer.Root, "code", createNew: true);
        var second = _session.Resolve(writer, writer.Root, "code", createNew: true);

        _session.Write(writer, first, "text", "first");
        writer.SetPrimitive(_session.Resolve(writer, second, "text"), "second").ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"text":"first"}}""");
    }

    [Fact]
    public void GivenChoiceWrittenAsOneType_WhenAnotherTypeIsWritten_ThenItIsRefused()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "value.ofType(string)", "text");

        writer.SetPrimitive(_session.Resolve(writer, writer.Root, "value.ofType(boolean)"), "true").ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueString":"text"}""");
    }

    [Fact]
    public void GivenWrittenPrimitive_WhenADifferentValueIsWritten_ThenConflictAndTheFirstValueStays()
    {
        var writer = _session.Create("Observation");
        var status = _session.Resolve(writer, writer.Root, "status");
        writer.SetPrimitive(status, "final").ShouldBeTrue();

        writer.SetPrimitive(status, "final").ShouldBeTrue();
        _session.Issues.ShouldBeEmpty();
        writer.SetPrimitive(_session.Resolve(writer, writer.Root, "status"), "amended").ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
    }

    [Fact]
    public void GivenHandlesThatNeverReceiveAValue_WhenBuilding_ThenTheyLeaveNoTrace()
    {
        var writer = _session.Create("Observation");
        _session.Resolve(writer, writer.Root, "component", createNew: true);
        _session.Resolve(writer, writer.Root, "code.coding.code");
        _session.Resolve(writer, writer.Root, "value.ofType(Quantity).unit");
        _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a').value");
        var written = _session.Resolve(writer, writer.Root, "component", createNew: true);
        _session.Resolve(writer, written, "interpretation.coding.display");
        _session.Write(writer, written, "code.text", "kept");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"text":"kept"}}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPendingHandleBelowAnOccurrence_WhenAWholeValueIsMergedThere_ThenTheValueFillsThePendingOccurrence()
    {
        var writer = _session.Create("Observation");
        var coding = _session.Resolve(writer, writer.Root, "code.coding");
        var value = _session.Resolve(writer, writer.Root, "value");

        writer.SetValue(_session.Resolve(writer, writer.Root, "code"), "CodeableConcept", JsonNode.Parse("""{"coding":[{"code":"85354-9"},{"code":"75367002"}]}""")!, null).ShouldBeTrue();
        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"valueString":"x"}""")!, null).ShouldBeTrue();
        _session.Write(writer, coding, "display", "Blood pressure panel");

        writer.ElementTypes(value).Select(type => type.Code).ShouldBe(["string"]);
        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","code":{"coding":[{"code":"85354-9","display":"Blood pressure panel"},{"code":"75367002"}]},"valueString":"x"}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUntypedChoiceHandle_WhenAResolveThroughItFails_ThenTheHandleKeepsAllItsTypes()
    {
        var writer = _session.Create("Observation");
        var value = _session.Resolve(writer, writer.Root, "value");

        writer.Resolve(writer.Root, "value.ofType(Quantity).notAField", false, WriterSession.Origin).ShouldBeNull();
        writer.Resolve(value, "as(Quantity).notAField", false, WriterSession.Origin).ShouldBeNull();

        writer.ElementTypes(value).Count.ShouldBe(11);
        writer.SetValue(value, "string", JsonValue.Create("x"), null).ShouldBeTrue();
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueString":"x"}""");
    }

    [Fact]
    public void GivenFailedResolveThroughWhere_WhenTheElementIsResolvedAgain_ThenNoPendingOccurrenceWasLeftBehind()
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, "component.where(code.coding.code='8480-6').notAField", false, WriterSession.Origin).ShouldBeNull();
        _session.Write(writer, writer.Root, "component.interpretation.text", "high");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"interpretation":[{"text":"high"}]}]}""");
    }

    [Fact]
    public void GivenComplexValues_WhenMergedIntoOneOccurrence_ThenDisjointKeysCombineAndConflictsAreRefusedWhole()
    {
        var writer = _session.Create("Observation");
        var code = _session.Resolve(writer, writer.Root, "code");

        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"text":"BP"}""")!, null).ShouldBeTrue();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"coding":[{"code":"85354-9"}],"text":"BP"}""")!, null).ShouldBeTrue();
        _session.Issues.ShouldBeEmpty();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"coding":[{"code":"other"}]}""")!, null).ShouldBeFalse();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"text":"other","id":"c1"}""")!, null).ShouldBeFalse();

        _session.Issues.Count.ShouldBe(2);
        _session.Issues.ShouldAllBe(i => i.Code == FhirConnectIssueCodes.FhirConflict);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"coding":[{"code":"85354-9"}],"text":"BP"}}""");
    }

    [Fact]
    public void GivenComplexValueAndPathWrites_WhenTheyTouchTheSameOccurrence_ThenTheyMerge()
    {
        var writer = _session.Create("Observation");
        var code = _session.Resolve(writer, writer.Root, "code");

        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"coding":[{"system":"http://loinc.org","code":"85354-9"}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, code, "coding.display", "Blood pressure panel");
        _session.Write(writer, code, "text", "BP");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"coding":[{"system":"http://loinc.org","code":"85354-9","display":"Blood pressure panel"}],"text":"BP"}}""");
    }
}
