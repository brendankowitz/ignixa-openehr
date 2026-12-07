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
    [MemberData(nameof(InvalidConvertedValues))]
    public void GivenConvertedValueBreakingTheLexicalRules_WhenSet_ThenInvalidValueIssueAndBuildAndSerializationSucceed(string path, string fhirType, JsonNode value)
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, path), fhirType, value, null).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
        FhirJson.ToJson(writer.Build()).ShouldBe("""{"resourceType":"Observation"}""");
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
        FhirJson.ToJson(writer.Build()).ShouldBe("""{"resourceType":"Observation"}""");
    }

    [Fact]
    public void GivenConvertedFiniteDouble_WhenSetAsDecimal_ThenItIsWrittenAsItsJsonNumber()
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, "value.ofType(Quantity).value"), "decimal", JsonValue.Create(1e-29), null).ShouldBeTrue();

        FhirJson.ToJson(writer.Build()).ShouldBe("""{"resourceType":"Observation","valueQuantity":{"value":1E-29}}""");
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
