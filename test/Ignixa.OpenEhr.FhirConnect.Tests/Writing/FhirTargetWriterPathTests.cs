// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>The FHIR path subset: dotted names through the R4 schema, <c>ofType</c>/<c>as</c>, and <c>where(path='literal')</c>.</summary>
public class FhirTargetWriterPathTests
{
    private readonly WriterSession _session = new();

    [Fact]
    public void GivenObservation_WhenWritingDottedPathThroughBackbone_ThenEachStepNestsBySchema()
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, writer.Root, "component.code.coding.code", "8480-6");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"coding":[{"code":"8480-6"}]}}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenNestedBackboneAndContentReference_WhenWriting_ThenTheirDefinitionsAreFound()
    {
        var writer = _session.Create("Questionnaire");

        _session.Write(writer, writer.Root, "item.item.enableWhen.question", "q1");
        _session.Write(writer, writer.Root, "item.item.linkId", "1.1");

        writer.Build().ShouldBeJson("""{"resourceType":"Questionnaire","item":[{"item":[{"linkId":"1.1","enableWhen":[{"question":"q1"}]}]}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("effective.ofType(dateTime)")]
    [InlineData("effective.as(dateTime)")]
    [InlineData("effective.as(DateTime)")]
    [InlineData("effective.as(DateTimeType)")]
    [InlineData("effective.ofType(FHIR.dateTime)")]
    public void GivenChoiceElement_WhenTypedWithOfTypeOrAs_ThenTheJsonKeyCarriesTheTypeSuffix(string path)
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, writer.Root, path, "2024-02-15T11:05:00+01:00");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","effectiveDateTime":"2024-02-15T11:05:00+01:00"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenChoiceElement_WhenTypedAsComplexAndNavigated_ThenChildrenLandInTheChoiceBranch()
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, writer.Root, "value.ofType(Quantity).value", "120");
        _session.Write(writer, writer.Root, "value.ofType(Quantity).unit", "mm[Hg]");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueQuantity":{"value":120,"unit":"mm[Hg]"}}""");
    }

    [Fact]
    public void GivenNonChoiceElement_WhenAssertedWithItsOwnType_ThenNoSuffixIsAdded()
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, writer.Root, "performer.as(Reference).display", "John Doe");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","performer":[{"display":"John Doe"}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTypeStepFirst_WhenResolvingBelowAChoiceHandle_ThenTheHandleTakesThatType()
    {
        var writer = _session.Create("Observation");
        var value = _session.Resolve(writer, writer.Root, "value");

        _session.Write(writer, value, "as(Quantity).unit", "mm[Hg]");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueQuantity":{"unit":"mm[Hg]"}}""");
    }

    [Theory]
    [InlineData("performer.as(Quantity)", "Observation.performer.as(Quantity)")]
    [InlineData("value.ofType(Organization)", "Observation.value.ofType(Organization)")]
    [InlineData("subject.as(Patient)", "Observation.subject.as(Patient)")]
    public void GivenIncompatibleType_WhenResolving_ThenSchemaIssueAndNoHandle(string path, string fhirPath)
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirSchema, fhirPath));
    }

    [Fact]
    public void GivenNoMatchingOccurrence_WhenResolvingWhere_ThenOneIsCreatedCarryingTheLiteral()
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, writer.Root, "identifier.where(system='urn:a').value", "A");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","identifier":[{"system":"urn:a","value":"A"}]}""");
    }

    [Fact]
    public void GivenMatchingOccurrences_WhenResolvingWhere_ThenTheFirstMatchIsSelected()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "identifier.where(system='urn:a').value", "A");
        _session.Write(writer, writer.Root, "identifier.where(system='urn:b').value", "B");
        writer.SetValue(
            _session.Resolve(writer, writer.Root, "identifier", createNew: true),
            "Identifier",
            JsonNode.Parse("""{"system":"urn:c","value":"C"}""")!,
            null).ShouldBeTrue();

        _session.Write(writer, writer.Root, "identifier.where(system='urn:a').type.text", "TA");
        _session.Write(writer, writer.Root, "identifier.where(system = 'urn:c').use", "official");

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","identifier":[
              {"type":{"text":"TA"},"system":"urn:a","value":"A"},
              {"system":"urn:b","value":"B"},
              {"use":"official","system":"urn:c","value":"C"}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenNestedWherePathAndEscapedLiteral_WhenResolving_ThenTheLiteralIsUnescapedAndWrittenThroughThePath()
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, writer.Root, @"component.where(code.coding.code='it\'s').value.ofType(string)", "x");
        _session.Write(writer, writer.Root, @"component.where(code.coding.code='it\'s').interpretation.text", "y");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"coding":[{"code":"it's"}]},"valueString":"x","interpretation":[{"text":"y"}]}]}""");
    }

    [Fact]
    public void GivenTwoWhereHandlesResolvedBeforeAnyWrite_WhenBothAreWritten_ThenTheyShareTheOccurrence()
    {
        var writer = _session.Create("Observation");
        var first = _session.Resolve(writer, writer.Root, "component.where(code.coding.code='8480-6')");
        var second = _session.Resolve(writer, writer.Root, "component.where(code.coding.code='8480-6')");
        var other = _session.Resolve(writer, writer.Root, "component.where(code.coding.code='8462-4')");

        _session.Write(writer, first, "value.ofType(Quantity).value", "120");
        _session.Write(writer, other, "value.ofType(Quantity).value", "80");
        _session.Write(writer, second, "interpretation.text", "high");

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","component":[
              {"code":{"coding":[{"code":"8480-6"}]},"valueQuantity":{"value":120},"interpretation":[{"text":"high"}]},
              {"code":{"coding":[{"code":"8462-4"}]},"valueQuantity":{"value":80}}]}
            """);
    }

    [Fact]
    public void GivenTrailingWhere_WhenResolvingWithNewOccurrence_ThenWhereStillSelectsBeforeCreating()
    {
        var writer = _session.Create("Observation");

        _session.Write(writer, _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a')", createNew: true), "value", "A");
        _session.Write(writer, _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a')", createNew: true), "use", "official");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","identifier":[{"use":"official","system":"urn:a","value":"A"}]}""");
    }

    [Fact]
    public void GivenWhereOccurrence_WhenItsDiscriminatorPathIsWrittenWithAnotherValue_ThenConflictAndNothingIsWritten()
    {
        var writer = _session.Create("Observation");
        var identifier = _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a')");

        writer.SetPrimitive(_session.Resolve(writer, identifier, "system"), "urn:b").ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Fact]
    public void GivenWhereOccurrence_WhenAWholeValueContradictsItsDiscriminator_ThenConflictAndTheOccurrenceStaysPending()
    {
        var writer = _session.Create("Observation");
        var identifier = _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a')");

        writer.SetValue(identifier, "Identifier", JsonNode.Parse("""{"system":"urn:b","value":"B"}""")!, null).ShouldBeFalse();
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
        _session.Issues.Clear();
        _session.Write(writer, identifier, "value", "A");
        _session.Write(writer, identifier, "system", "urn:a");
        writer.SetValue(identifier, "Identifier", JsonNode.Parse("""{"system":"urn:a","use":"official"}""")!, null).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","identifier":[{"use":"official","system":"urn:a","value":"A"}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPendingWhereHandle_WhenAMergedValueBringsAMatchingOccurrence_ThenTheHandleIsBoundToIt()
    {
        var writer = _session.Create("Observation");
        var identifier = _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a')");

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"identifier":[{"system":"urn:b","value":"B"},{"system":"urn:a","value":"A"}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, identifier, "use", "official");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","identifier":[{"system":"urn:b","value":"B"},{"use":"official","system":"urn:a","value":"A"}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTwoPendingFiltersMatchingOneImportedItem_WhenBothAreWritten_ThenBothLandInThatItem()
    {
        var writer = _session.Create("Observation");
        var bySystem = _session.Resolve(writer, writer.Root, "identifier.where(system='urn:a')");
        var byValue = _session.Resolve(writer, writer.Root, "identifier.where(value='A')");
        var byValueType = _session.Resolve(writer, byValue, "type");

        writer.SetValue(writer.Root, "Observation", JsonNode.Parse("""{"identifier":[{"system":"urn:a","value":"A"}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, bySystem, "use", "official");
        _session.Write(writer, byValueType, "text", "MRN");
        _session.Write(writer, byValue, "system", "urn:a");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","identifier":[{"use":"official","type":{"text":"MRN"},"system":"urn:a","value":"A"}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPendingHandlesForImportedAndOtherItems_WhenMergedAndWritten_ThenImportedItemsKeepTheirOrderAndOtherPendingOnesFollow()
    {
        var writer = _session.Create("Questionnaire");
        var third = _session.Resolve(writer, writer.Root, "item.where(linkId='3')");
        var second = _session.Resolve(writer, writer.Root, "item.where(linkId='2')");

        writer.SetValue(writer.Root, "Questionnaire", JsonNode.Parse("""{"item":[{"linkId":"1","type":"group"},{"linkId":"2","type":"string"}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, third, "type", "boolean");
        _session.Write(writer, second, "text", "Second");

        writer.Build().ShouldBeJson("""
            {"resourceType":"Questionnaire","item":[
              {"linkId":"1","type":"group"},
              {"linkId":"2","text":"Second","type":"string"},
              {"linkId":"3","type":"boolean"}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenWhereOccurrence_WhenAWholeValueMatchesItsLiteralOnALaterItem_ThenItIsWrittenWithoutAConflict()
    {
        var writer = _session.Create("Observation");
        var code = _session.Resolve(writer, writer.Root, "code.where(coding.code='b')");

        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"coding":[{"code":"a"},{"code":"b"}]}""")!, null).ShouldBeTrue();
        _session.Write(writer, code, "text", "BP");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"coding":[{"code":"a"},{"code":"b"}],"text":"BP"}}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUnknownElement_WhenResolving_ThenPositionedSchemaIssue()
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, "component.foo", false, WriterSession.Origin).ShouldBeNull();

        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column, issue.Pointer)
            .ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirSchema, "Observation.component.foo", "test.yml", 3, 5, string.Empty));
        issue.Message.ShouldContain("mapping 'test'");
        issue.Message.ShouldContain("'foo'");
    }

    [Theory]
    [InlineData("component[0].code")]
    [InlineData("(code).text")]
    [InlineData("code.where(text='a' and id='b')")]
    [InlineData("identifier.where(system='a' and value='b')")]
    public void GivenUnsupportedConstructAtAnOrdinaryTarget_WhenResolving_ThenPathIssueAndNoHandle(string path)
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirPath, "Observation." + path));
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Theory]
    [InlineData("subject.resolve()")]
    [InlineData("reasonReference.resolve().as(Condition).code")]
    [InlineData("code.coding.first()")]
    [InlineData("code | category")]
    [InlineData("code.text = 'x'")]
    [InlineData("$resource.code")]
    [InlineData("%resource.code")]
    [InlineData("^.code")]
    [InlineData("code.")]
    [InlineData(".code")]
    [InlineData("code..text")]
    [InlineData("where(status='final')")]
    [InlineData("identifier.where(system=1a)")]
    [InlineData("identifier.where(system='unterminated)")]
    [InlineData("value.ofType()")]
    [InlineData("value.ofType(Quantity")]
    public void GivenUnsupportedConstructAtAnUnprovenTarget_WhenResolving_ThenPathIssueAndTheResourceIsWithheld(string path)
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        _session.Issues.Select(issue => (issue.Code, issue.FhirPath)).ShouldBe(
        [
            (FhirConnectIssueCodes.FhirPath, "Observation." + path),
            (FhirConnectIssueCodes.ResourceWithheld, "Observation." + path),
        ]);
        writer.Build().ShouldBeNull();
    }

    [Fact]
    public void GivenChoiceWithoutType_WhenNavigatingIntoIt_ThenSchemaIssue()
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, "value.unit", false, WriterSession.Origin).ShouldBeNull();

        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirSchema, "Observation.value.unit"));
        issue.Message.ShouldContain("choice");
    }

    [Theory]
    [InlineData("status.value")]
    [InlineData("code.coding.code.extension")]
    public void GivenStepThatCannotBeWrittenThrough_WhenResolving_ThenSchemaIssue(string path)
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Theory]
    [InlineData("identifier.where(foo='x')")]
    [InlineData("identifier.where(type='x')")]
    [InlineData("identifier.where(period.start.value='x')")]
    public void GivenWherePathThatIsNotAPrimitiveElement_WhenResolving_ThenSchemaIssue(string path)
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Fact]
    public void GivenHandles_WhenAskingElementTypes_ThenSchemaTypesIncludingChoicesAreReported()
    {
        var writer = _session.Create("Observation");

        var value = _session.Resolve(writer, writer.Root, "value");

        writer.ElementTypes(writer.Root).Select(type => type.Code).ShouldBe(["Observation"]);
        writer.ElementTypes(_session.Resolve(writer, writer.Root, "status")).Select(type => type.Code).ShouldBe(["code"]);
        writer.ElementTypes(_session.Resolve(writer, writer.Root, "component")).Select(type => type.Code).ShouldBe(["BackboneElement"]);
        writer.ElementTypes(value).Select(type => type.Code)
            .ShouldBe(["Quantity", "CodeableConcept", "string", "boolean", "integer", "Range", "Ratio", "SampledData", "time", "dateTime", "Period"]);
        writer.ElementTypes(_session.Resolve(writer, writer.Root, "value.ofType(Quantity)")).Select(type => type.Code).ShouldBe(["Quantity"]);
        writer.ElementTypes(value).Select(type => type.Code).ShouldBe(["Quantity"], "the pending choice occurrence was reused and took the requested type");
    }

    [Fact]
    public void GivenEmptyPath_WhenResolving_ThenTheSameOccurrenceIsAddressed()
    {
        var writer = _session.Create("Observation");
        var component = _session.Resolve(writer, writer.Root, "component", createNew: true);

        _session.Write(writer, _session.Resolve(writer, component, string.Empty), "code.text", "systolic");
        _session.Write(writer, component, "interpretation.text", "high");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"text":"systolic"},"interpretation":[{"text":"high"}]}]}""");
    }

    [Fact]
    public void GivenEmptyPath_WhenAskingForANewOccurrence_ThenPathIssue()
    {
        var writer = _session.Create("Observation");

        var code = _session.Resolve(writer, writer.Root, "code");

        writer.Resolve(code, string.Empty, true, WriterSession.Origin).ShouldBeNull();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
    }
}
