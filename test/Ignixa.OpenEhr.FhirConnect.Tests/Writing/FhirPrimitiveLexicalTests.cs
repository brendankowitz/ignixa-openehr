// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// FHIR R4 primitive lexical rules (boolean, integer, positiveInt, unsignedInt, decimal, date, dateTime, instant, time)
/// enforced for manual constants and converted values alike; decimals keep their exact text.
/// </summary>
public class FhirPrimitiveLexicalTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("constant")]
    [InlineData("value")]
    [InlineData("parsed value")]
    [InlineData("complex")]
    [InlineData("metadata")]
    [InlineData("where")]
    public void GivenIllFormedUtf16_WhenWrittenByAnyRoute_ThenItIsRefusedWithoutEchoingIt(string route)
    {
        const string LoneSurrogate = "sample \uD800 text";
        var writer = _session.Create("Observation");
        var accepted = route switch
        {
            "constant" => writer.SetPrimitive(_session.Resolve(writer, writer.Root, "code.text"), LoneSurrogate),
            "value" => writer.SetValue(_session.Resolve(writer, writer.Root, "code.text"), "string", JsonValue.Create(LoneSurrogate), null),
            "parsed value" => SetParsed(writer, "code.text", "string", "\"sample \\uD800 text\""),
            "complex" => writer.SetValue(_session.Resolve(writer, writer.Root, "code"), "CodeableConcept", new JsonObject { ["text"] = LoneSurrogate }, null),
            "metadata" => writer.SetValue(_session.Resolve(writer, writer.Root, "code.text"), "string", JsonValue.Create("sample"), new JsonObject { ["id"] = LoneSurrogate }),
            _ => writer.Resolve(writer.Root, "code.coding.where(display='" + LoneSurrogate + "').code", false, WriterSession.Origin) is { } target
                && writer.SetPrimitive(target, "R"),
        };

        // Ill-formed text is not a FHIR string: kept, it would serialize as U+FFFD, a different value.
        accepted.ShouldBeFalse();
        (writer.Build()?.ToJsonString() ?? string.Empty).ShouldNotContain("sample");
        _session.Issues.ShouldNotBeEmpty();
        _session.Issues.ShouldAllBe(issue => !issue.Message.Contains('\uD800') && !issue.Message.Contains("sample", StringComparison.Ordinal));
    }

    private bool SetParsed(FhirTargetWriter writer, string path, string fhirType, string json)
    {
        try
        {
            return writer.SetValue(_session.Resolve(writer, writer.Root, path), fhirType, JsonNode.Parse(json)!, null);
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    [Theory]
    [InlineData("Observation", "value.ofType(Quantity).value", "1e-29", """{"valueQuantity":{"value":1e-29}}""")]
    [InlineData("Observation", "value.ofType(Quantity).value", "0.00000000000000000000000000000123", """{"valueQuantity":{"value":0.00000000000000000000000000000123}}""")]
    [InlineData("Observation", "value.ofType(Quantity).value", "-12345678901234567890.123456789012345", """{"valueQuantity":{"value":-12345678901234567890.123456789012345}}""")]
    [InlineData("Observation", "value.ofType(Quantity).value", "0", """{"valueQuantity":{"value":0}}""")]
    [InlineData("Observation", "value.ofType(integer)", "0", """{"valueInteger":0}""")]
    [InlineData("Observation", "value.ofType(integer)", "2147483647", """{"valueInteger":2147483647}""")]
    [InlineData("Observation", "value.ofType(integer)", "-2147483648", """{"valueInteger":-2147483648}""")]
    [InlineData("Observation", "value.ofType(SampledData).dimensions", "1", """{"valueSampledData":{"dimensions":1}}""")]
    [InlineData("Patient", "birthDate", "2024", """{"birthDate":"2024"}""")]
    [InlineData("Patient", "birthDate", "2024-02-15", """{"birthDate":"2024-02-15"}""")]
    [InlineData("Observation", "effective.ofType(dateTime)", "2024-02", """{"effectiveDateTime":"2024-02"}""")]
    [InlineData("Observation", "effective.ofType(dateTime)", "2024-02-15T11:05:00.123+01:00", """{"effectiveDateTime":"2024-02-15T11:05:00.123+01:00"}""")]
    [InlineData("Observation", "issued", "2024-02-15T11:05:00Z", """{"issued":"2024-02-15T11:05:00Z"}""")]
    [InlineData("Observation", "issued", "2016-12-31T23:59:60Z", """{"issued":"2016-12-31T23:59:60Z"}""")]
    [InlineData("Patient", "birthDate", "2000-02-29", """{"birthDate":"2000-02-29"}""")]
    [InlineData("Observation", "value.ofType(time)", "23:59:60", """{"valueTime":"23:59:60"}""")]
    public void GivenLexicallyValidConstant_WhenWritten_ThenItIsWrittenExactly(string resourceType, string path, string text, string expectedContent)
    {
        var writer = _session.Create(resourceType);

        _session.Write(writer, writer.Root, path, text);

        var expected = JsonNode.Parse(expectedContent)!.AsObject();
        expected.Insert(0, "resourceType", resourceType);
        writer.Build().ShouldBeJson(expected.ToJsonString());
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Observation", "value.ofType(Quantity).value", "01.5")]
    [InlineData("Observation", "value.ofType(Quantity).value", "1.")]
    [InlineData("Observation", "value.ofType(Quantity).value", ".5")]
    [InlineData("Observation", "value.ofType(Quantity).value", "+1.5")]
    [InlineData("Observation", "value.ofType(Quantity).value", "1e")]
    [InlineData("Observation", "value.ofType(Quantity).value", "NaN")]
    [InlineData("Observation", "value.ofType(Quantity).value", "Infinity")]
    [InlineData("Observation", "value.ofType(integer)", "007")]
    [InlineData("Observation", "value.ofType(integer)", "4.0")]
    [InlineData("Observation", "value.ofType(integer)", "-0")]
    [InlineData("Observation", "value.ofType(integer)", "2147483648")]
    [InlineData("Observation", "value.ofType(integer)", "1e3")]
    [InlineData("Observation", "value.ofType(SampledData).dimensions", "0")]
    [InlineData("Observation", "value.ofType(SampledData).dimensions", "01")]
    [InlineData("Patient", "multipleBirth.ofType(boolean)", "TRUE")]
    [InlineData("Patient", "birthDate", "2024-13-01")]
    [InlineData("Patient", "birthDate", "24-01-01")]
    [InlineData("Patient", "birthDate", "2024-02-15T11:05:00Z")]
    [InlineData("Observation", "effective.ofType(dateTime)", "2024-02-15T11:05:00")]
    [InlineData("Observation", "effective.ofType(dateTime)", "2024-02-15T25:00:00Z")]
    [InlineData("Observation", "effective.ofType(dateTime)", "yesterday")]
    [InlineData("Observation", "issued", "2024-02-15")]
    [InlineData("Observation", "value.ofType(time)", "25:00:00")]
    [InlineData("Observation", "value.ofType(time)", "11:05")]
    public void GivenLexicallyInvalidConstant_WhenWritten_ThenInvalidValueIssueAndNothingWritten(string resourceType, string path, string text)
    {
        var writer = _session.Create(resourceType);

        writer.SetPrimitive(_session.Resolve(writer, writer.Root, path), text).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
        writer.Build().ShouldBeJson($$"""{"resourceType":"{{resourceType}}"}""");
    }

    [Theory]
    [InlineData("id", "obs-1.a")]
    [InlineData("status", "entered-in-error")]
    [InlineData("code.coding.code", "has single spaces")]
    [InlineData("extension.value.ofType(oid)", "urn:oid:1.2.840.10008")]
    [InlineData("extension.value.ofType(uuid)", "urn:uuid:6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b")]
    [InlineData("identifier.system", "urn:a")]
    [InlineData("extension.value.ofType(url)", "https://example.org/a?b=c")]
    [InlineData("extension.value.ofType(canonical)", "http://example.org/StructureDefinition/x|1.0")]
    [InlineData("code.text", "line one\nline two\t ")]
    [InlineData("note.text", "**markdown**")]
    [InlineData("extension.value.ofType(base64Binary)", "QUJD")]
    [InlineData("extension.value.ofType(base64Binary)", "a/b+QQ==")]
    [InlineData("extension.value.ofType(base64Binary)", "QUJD\nQUJD QQ==")]
    public void GivenLexicallyValidStringPrimitive_WhenWrittenAsConstantAndAsConvertedValue_ThenBothAreAccepted(string path, string text)
    {
        var constant = _session.Create("Observation");
        var converted = _session.Create("Observation");
        var target = _session.Resolve(converted, converted.Root, path);

        constant.SetPrimitive(_session.Resolve(constant, constant.Root, path), text).ShouldBeTrue();
        converted.SetValue(target, converted.ElementTypes(target)[0].Code, JsonValue.Create(text), null).ShouldBeTrue();

        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("id", "has space")]
    [InlineData("extension.value.ofType(date)", "1900-02-29")]
    [InlineData("effective.ofType(dateTime)", "2024-04-31")]
    [InlineData("issued", "2023-02-29T23:59:60Z")]
    [InlineData("id", "")]
    [InlineData("id", "a0123456789012345678901234567890123456789012345678901234567890123")]
    [InlineData("status", "a  b")]
    [InlineData("status", " final")]
    [InlineData("status", "final ")]
    [InlineData("status", "")]
    [InlineData("extension.value.ofType(oid)", "1.2.3")]
    [InlineData("extension.value.ofType(oid)", "urn:oid:1.02")]
    [InlineData("extension.value.ofType(uuid)", "urn:uuid:6F1A2B3C-4D5E-4F60-8A7B-9C0D1E2F3A4B")]
    [InlineData("extension.value.ofType(uuid)", "6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b")]
    [InlineData("identifier.system", "urn:a b")]
    [InlineData("identifier.system", "")]
    [InlineData("extension.value.ofType(url)", "http://example.org/a b")]
    [InlineData("extension.value.ofType(canonical)", "http://example.org/x |1.0")]
    [InlineData("code.text", "")]
    [InlineData("note.text", "")]
    [InlineData("extension.value.ofType(base64Binary)", "QUJ")]
    [InlineData("extension.value.ofType(base64Binary)", "!!!!")]
    [InlineData("extension.value.ofType(base64Binary)", "====")]
    [InlineData("extension.value.ofType(base64Binary)", "QUJD=")]
    [InlineData("extension.value.ofType(base64Binary)", " ")]
    public void GivenLexicallyInvalidStringPrimitive_WhenWrittenAsConstantOrAsConvertedValue_ThenInvalidValueAndNothingWritten(string path, string text)
    {
        var constant = _session.Create("Observation");
        var converted = _session.Create("Observation");
        var target = _session.Resolve(converted, converted.Root, path);

        constant.SetPrimitive(_session.Resolve(constant, constant.Root, path), text).ShouldBeFalse();
        converted.SetValue(target, converted.ElementTypes(target)[0].Code, JsonValue.Create(text), null).ShouldBeFalse();

        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCodes.InvalidValue]);
        constant.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
        converted.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Fact]
    public void GivenBinaryData_WhenItIsOnlyPadding_ThenInvalidValue()
    {
        var writer = _session.Create("Binary");

        writer.SetPrimitive(_session.Resolve(writer, writer.Root, "data"), "====").ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
    }

    /// <summary>
    /// <c>div</c> is the FHIRPath integer-division keyword, so the write-path dialect refuses it as a name (the approved
    /// reserved-name refusal) before the schema sees it; a Narrative written whole is refused because narrative is not
    /// supported. Either way nothing is written, and the unparseable path withholds its resource. The retired parser accepted these shapes (fixture rows <c>a.div</c> and
    /// <c>a.where(div='x')</c>, pinned in <see cref="PublishedFhirPathRouteTests"/>); the schema checks they reached are
    /// pinned below.
    /// </summary>
    [Fact]
    public void GivenNarrativeDiv_WhenWrittenInAnyWay_ThenRefused()
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, "text.div", false, WriterSession.Origin).ShouldBeNull();
        writer.SetValue(_session.Resolve(writer, writer.Root, "text"), "Narrative", JsonNode.Parse("""{"status":"generated","div":"<div xmlns=\"http://www.w3.org/1999/xhtml\">x</div>"}""")!, null).ShouldBeFalse();
        writer.Resolve(writer.Root, "text.where(div='x').status", false, WriterSession.Origin).ShouldBeNull();

        _session.Issues.Select(issue => (issue.Code, issue.Message)).ShouldBe(
        [
            (FhirConnectIssueCodes.FhirPath, "mapping 'test': the name at position 5 is a reserved FHIRPath keyword"),
            (FhirConnectIssueCodes.ResourceWithheld, "mapping 'test': security label could not be written; resource withheld"),
            (FhirConnectIssueCodes.FhirSchema, "mapping 'test': the Narrative value does not fit the schema: narrative (xhtml) is not supported in v0.1, so it is not written"),
            (FhirConnectIssueCodes.FhirPath, "mapping 'test': the name at position 11 is a reserved FHIRPath keyword"),
        ]);
        writer.Build().ShouldBeNull("the published parser refuses the keyword too, so nothing proves what the path addressed");
    }

    // The parser refusal above shadows the writer's own xhtml refusals. They stay as defence in depth (the writer does
    // not rely on the path dialect to keep narrative out), so these tests hand the writer the steps the parser refuses.
    [Fact]
    public void GivenWhereStepComparingNarrativeDiv_WhenResolvedPastTheParser_ThenNarrativeRefused()
    {
        var writer = _session.Create("Observation");

        PathResolver.Resolve(writer.Root.Node, [PathStep.Element("text"), PathStep.Where(["div"], "x"), PathStep.Element("status")], createNew: false, out var failure)
            .ShouldBeNull();

        failure.ShouldBe(WriteFailure.Schema(WriteFailure.NarrativeUnsupportedMessage));
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Theory]
    [InlineData("constant")]
    [InlineData("value")]
    public void GivenNarrativeDivHandle_WhenWrittenPastTheParser_ThenNarrativeRefused(string route)
    {
        var writer = _session.Create("Observation");
        var div = NarrativeDiv(writer);

        var accepted = route == "constant"
            ? writer.SetPrimitive(div, "<div xmlns=\"http://www.w3.org/1999/xhtml\">x</div>")
            : writer.SetValue(div, "xhtml", JsonValue.Create("<div xmlns=\"http://www.w3.org/1999/xhtml\">x</div>"), null);

        accepted.ShouldBeFalse();
        _session.SingleIssue().ShouldSatisfyAllConditions(
            issue => issue.Code.ShouldBe(FhirConnectIssueCodes.FhirSchema),
            issue => issue.Message.ShouldBe("mapping 'test': narrative (xhtml) is not supported in v0.1, so it is not written"),
            issue => issue.FhirPath.ShouldBe(div.Path));
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    /// <summary>The handle <c>Resolve(root, "text.div")</c> would return if the parser admitted <c>div</c>: its steps resolved and committed as one resolve.</summary>
    private static FhirWriteTarget NarrativeDiv(FhirTargetWriter writer)
    {
        var node = PathResolver.Resolve(writer.Root.Node, [PathStep.Element("text"), PathStep.Element("div")], createNew: false, out _).ShouldNotBeNull();
        writer.Journal.Commit();
        return new FhirWriteTarget(writer, node, writer.Root.Path + ".text.div", WriterSession.Origin);
    }

    [Theory]
    [MemberData(nameof(InvalidConvertedValues))]
    public void GivenConvertedValueBreakingTheLexicalRules_WhenSet_ThenInvalidValueIssueAndBuildAndSerializationSucceed(string path, string fhirType, JsonNode value)
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, path), fhirType, value, null).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
        FhirJson.ToJson(writer.Build().ShouldNotBeNull()).ShouldBe("""{"resourceType":"Observation"}""");
    }

    [Fact]
    public void GivenComplexValueWithANonFiniteOrInexactNumber_WhenSet_ThenSchemaIssueAndBuildSucceeds()
    {
        var writer = _session.Create("Observation");
        var quantity = new JsonObject { ["value"] = JsonValue.Create(double.NaN) };
        var sampled = new JsonObject { ["dimensions"] = JsonValue.Create(4.2) };

        writer.SetValue(_session.Resolve(writer, writer.Root, "value.ofType(Quantity)"), "Quantity", quantity, null).ShouldBeFalse();
        writer.SetValue(_session.Resolve(writer, writer.Root, "component.value.ofType(SampledData)"), "SampledData", sampled, null).ShouldBeFalse();

        _session.Issues.Count.ShouldBe(2);
        FhirJson.ToJson(writer.Build().ShouldNotBeNull()).ShouldBe("""{"resourceType":"Observation"}""");
    }

    [Fact]
    public void GivenConvertedFiniteDouble_WhenSetAsDecimal_ThenItIsWrittenAsItsJsonNumber()
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, "value.ofType(Quantity).value"), "decimal", JsonValue.Create(1e-29), null).ShouldBeTrue();

        FhirJson.ToJson(writer.Build().ShouldNotBeNull()).ShouldBe("""{"resourceType":"Observation","valueQuantity":{"value":1E-29}}""");
    }

    public static TheoryData<string, string, JsonNode> InvalidConvertedValues() => new()
    {
        { "value.ofType(integer)", "integer", JsonValue.Create(4.2) },
        { "value.ofType(integer)", "integer", JsonNode.Parse("4.5")! },
        { "value.ofType(integer)", "integer", JsonValue.Create(3_000_000_000L) },
        { "value.ofType(Quantity).value", "decimal", JsonValue.Create(double.NaN) },
        { "value.ofType(Quantity).value", "decimal", JsonValue.Create(double.PositiveInfinity) },
        { "value.ofType(Quantity).value", "decimal", JsonValue.Create(float.NegativeInfinity) },
        { "value.ofType(SampledData).dimensions", "positiveInt", JsonValue.Create(0) },
        { "effective.ofType(dateTime)", "dateTime", JsonValue.Create("2024-02-15T11:05:00") },
        { "issued", "instant", JsonValue.Create("2024-02-15") },
        { "value.ofType(time)", "time", JsonValue.Create("7pm") },
    };
}
