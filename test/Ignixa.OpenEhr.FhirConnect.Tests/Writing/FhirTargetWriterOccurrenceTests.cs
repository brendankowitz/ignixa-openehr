// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Occurrence handles: reuse, new occurrences, singleton protection and lazy materialization.</summary>
public class FhirTargetWriterOccurrenceTests
{
    private readonly WriterSession _session = new();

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
