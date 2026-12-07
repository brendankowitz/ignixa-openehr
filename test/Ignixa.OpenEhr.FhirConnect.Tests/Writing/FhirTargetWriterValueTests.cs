// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Writing converted values (<c>SetValue</c>) and manual constants (<c>SetPrimitive</c>).</summary>
public class FhirTargetWriterValueTests
{
    private readonly WriterSession _session = new();

    [Fact]
    public void GivenPrimitiveWithElementMetadata_WhenWriting_ThenUnderscoreKeyFollowsTheValue()
    {
        var writer = _session.Create("Observation");
        var extension = JsonNode.Parse("""{"extension":[{"url":"http://example.org/x","valueBoolean":true}]}""")!.AsObject();

        writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", JsonValue.Create("final"), extension).ShouldBeTrue();
        _session.Write(writer, writer.Root, "code.text", "BP");

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final","_status":{"extension":[{"url":"http://example.org/x","valueBoolean":true}]},"code":{"text":"BP"}}""");
    }

    [Fact]
    public void GivenRepeatingPrimitive_WhenSomeItemsCarryMetadata_ThenTheUnderscoreArrayIsAlignedWithNulls()
    {
        var writer = _session.Create("Patient");
        var name = _session.Resolve(writer, writer.Root, "name", createNew: true);

        writer.SetValue(_session.Resolve(writer, name, "given", createNew: true), "string", JsonValue.Create("Anna"), null).ShouldBeTrue();
        writer.SetValue(_session.Resolve(writer, name, "given", createNew: true), "string", JsonValue.Create("Maria"), new JsonObject { ["id"] = "g2" }).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Patient","name":[{"given":["Anna","Maria"],"_given":[null,{"id":"g2"}]}]}""");
    }

    [Fact]
    public void GivenPrimitiveElementOnly_WhenWritingThroughAComplexValue_ThenValueSlotIsNull()
    {
        var writer = _session.Create("Patient");

        writer.SetValue(
            _session.Resolve(writer, writer.Root, "name", createNew: true),
            "HumanName",
            JsonNode.Parse("""{"given":["Anna",null],"_given":[null,{"id":"masked"}],"family":"Muster"}""")!,
            null).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Patient","name":[{"family":"Muster","given":["Anna",null],"_given":[null,{"id":"masked"}]}]}""");
    }

    [Theory]
    [InlineData("Patient", "active", "true", """{"resourceType":"Patient","active":true}""")]
    [InlineData("Patient", "active", "false", """{"resourceType":"Patient","active":false}""")]
    [InlineData("Observation", "value.ofType(integer)", "-42", """{"resourceType":"Observation","valueInteger":-42}""")]
    [InlineData("Observation", "value.ofType(Quantity).value", "1.50", """{"resourceType":"Observation","valueQuantity":{"value":1.50}}""")]
    [InlineData("Observation", "value.ofType(Quantity).value", "-0.001", """{"resourceType":"Observation","valueQuantity":{"value":-0.001}}""")]
    [InlineData("Observation", "value.ofType(boolean)", "true", """{"resourceType":"Observation","valueBoolean":true}""")]
    [InlineData("Observation", "status", "final", """{"resourceType":"Observation","status":"final"}""")]
    [InlineData("Observation", "value.ofType(string)", "42", """{"resourceType":"Observation","valueString":"42"}""")]
    [InlineData("Patient", "multipleBirth.ofType(integer)", "2", """{"resourceType":"Patient","multipleBirthInteger":2}""")]
    [InlineData("Observation", "value.ofType(SampledData).dimensions", "3", """{"resourceType":"Observation","valueSampledData":{"dimensions":3}}""")]
    [InlineData("Observation", "value.ofType(SampledData).dimensions", "+3", """{"resourceType":"Observation","valueSampledData":{"dimensions":3}}""")]
    public void GivenManualConstant_WhenWritten_ThenItTakesTheSchemaPrimitiveJsonType(string resourceType, string path, string text, string expected)
    {
        var writer = _session.Create(resourceType);

        _session.Write(writer, writer.Root, path, text);

        writer.Build().ShouldBeJson(expected);
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Patient", "active", "True")]
    [InlineData("Patient", "active", "yes")]
    [InlineData("Observation", "value.ofType(integer)", "4.2")]
    [InlineData("Observation", "value.ofType(integer)", "99999999999")]
    [InlineData("Observation", "value.ofType(integer)", " 4")]
    [InlineData("Observation", "value.ofType(Quantity).value", "abc")]
    [InlineData("Observation", "value.ofType(Quantity).value", "1,5")]
    [InlineData("Observation", "value.ofType(SampledData).dimensions", "0")]
    [InlineData("Observation", "value.ofType(SampledData).dimensions", "-1")]
    public void GivenManualConstantThatDoesNotParse_WhenWritten_ThenInvalidValueIssueAndNothingWritten(string resourceType, string path, string text)
    {
        var writer = _session.Create(resourceType);

        writer.SetPrimitive(_session.Resolve(writer, writer.Root, path), text).ShouldBeFalse();

        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.InvalidValue));
        issue.FhirPath.ShouldBe(resourceType + "." + path);
        writer.Build().ShouldBeJson($$"""{"resourceType":"{{resourceType}}"}""");
    }

    [Fact]
    public void GivenUntypedChoiceHandle_WhenSettingAManualConstant_ThenSchemaIssue()
    {
        var writer = _session.Create("Observation");

        writer.SetPrimitive(_session.Resolve(writer, writer.Root, "value"), "x").ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Fact]
    public void GivenUntypedChoiceHandle_WhenSettingATypedValue_ThenTheValueChoosesTheBranch()
    {
        var writer = _session.Create("Observation");
        var value = _session.Resolve(writer, writer.Root, "value");

        writer.SetValue(value, "Quantity", JsonNode.Parse("""{"value":120,"unit":"mm[Hg]","system":"http://unitsofmeasure.org","code":"mm[Hg]"}""")!, null).ShouldBeTrue();

        writer.ElementTypes(value).Select(type => type.Code).ShouldBe(["Quantity"]);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueQuantity":{"value":120,"unit":"mm[Hg]","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}""");
    }

    [Theory]
    [InlineData("status", "boolean", "true")]
    [InlineData("status", "code", "5")]
    [InlineData("status", "code", """{"a":1}""")]
    [InlineData("code", "CodeableConcept", "\"text\"")]
    [InlineData("code", "CodeableConcept", """{"txt":"x"}""")]
    [InlineData("code", "CodeableConcept", """{"text":5}""")]
    [InlineData("code", "CodeableConcept", """{"coding":{"code":"x"}}""")]
    [InlineData("code", "CodeableConcept", """{"text":["a"]}""")]
    [InlineData("code", "CodeableConcept", """{"text":null}""")]
    [InlineData("code", "CodeableConcept", """{"resourceType":"Patient"}""")]
    [InlineData("value", "Organization", """{"name":"x"}""")]
    [InlineData("value", "Quantity", """{"valueQuantity":1}""")]
    public void GivenValueThatDoesNotFitTheSchema_WhenSet_ThenSchemaIssueAndNothingWritten(string path, string fhirType, string json)
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, path), fhirType, JsonNode.Parse(json)!, null).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Theory]
    [InlineData("""{"valueString":"a","valueBoolean":true}""")]
    [InlineData("""{"valueBoolean":true,"valueString":"a"}""")]
    [InlineData("""{"valueQuantity":{"value":1},"valueString":"a"}""")]
    [InlineData("""{"valueString":"a","valueQuantity":{"value":1}}""")]
    public void GivenValueWithTwoBranchesOfOneChoice_WhenSet_ThenSchemaIssueNothingWrittenAndBuildSucceeds(string json)
    {
        var writer = _session.Create("Observation");
        var component = _session.Resolve(writer, writer.Root, "component", createNew: true);

        writer.SetValue(component, "BackboneElement", JsonNode.Parse(json)!, null).ShouldBeFalse();
        _session.Write(writer, component, "code.text", "kept");

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","component":[{"code":{"text":"kept"}}]}""");
    }

    [Fact]
    public void GivenValueOwnedByAnotherDocument_WhenSet_ThenItIsCopiedAndLaterCallerChangesDoNotLeak()
    {
        var writer = _session.Create("Observation");
        var owner = JsonNode.Parse("""{"wrapped":{"text":"BP"},"element":{"id":"s1"},"status":"final"}""")!.AsObject();

        writer.SetValue(_session.Resolve(writer, writer.Root, "code"), "CodeableConcept", owner["wrapped"]!, null).ShouldBeTrue();
        writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", owner["status"]!, owner["element"]!.AsObject()).ShouldBeTrue();
        owner["wrapped"]!["text"] = "changed";
        owner["element"]!["id"] = "changed";

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final","_status":{"id":"s1"},"code":{"text":"BP"}}""");
    }
}
