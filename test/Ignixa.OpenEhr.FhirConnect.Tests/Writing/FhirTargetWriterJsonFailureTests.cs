// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>JSON the System.Text.Json node model can hold but not convert or compare is refused with an issue; the writer stays usable.</summary>
public class FhirTargetWriterJsonFailureTests
{
    private const string Oversized = "1e99999999999";

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenDecimalWithAnExponentBeyondComparison_WhenWrittenAsConstantValueOrWhereLiteral_ThenInvalidValueAndLaterWritesSucceed()
    {
        var writer = _session.Create("Observation");

        writer.SetPrimitive(_session.Resolve(writer, writer.Root, "value.ofType(Quantity).value"), Oversized).ShouldBeFalse();
        writer.SetValue(_session.Resolve(writer, writer.Root, "value.ofType(Quantity).value"), "decimal", JsonNode.Parse(Oversized)!, null).ShouldBeFalse();
        writer.Resolve(writer.Root, $"referenceRange.where(low.value='{Oversized}').text", false, WriterSession.Origin).ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCodes.InvalidValue]);

        _session.Write(writer, writer.Root, "referenceRange.low.value", "1");
        _session.Write(writer, writer.Root, "value.ofType(Quantity).value", "2");
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueQuantity":{"value":2},"referenceRange":[{"low":{"value":1}}]}""");
        _session.Issues.Count.ShouldBe(3);
    }

    [Fact]
    public void GivenStringValueBackedByANonStringClrType_WhenSet_ThenRefusedWithAnIssueInsteadOfThrowing()
    {
        var writer = _session.Create("Observation");
        var instant = JsonValue.Create(DateTimeOffset.Parse("2024-02-15T11:05:00+01:00", System.Globalization.CultureInfo.InvariantCulture));

        writer.SetValue(_session.Resolve(writer, writer.Root, "effective.ofType(dateTime)"), "dateTime", instant, null).ShouldBeFalse();
        writer.SetValue(_session.Resolve(writer, writer.Root, "value.ofType(Period)"), "Period", new JsonObject { ["start"] = instant.DeepClone() }, null).ShouldBeFalse();
        writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", JsonValue.Create(Guid.Empty), null).ShouldBeFalse();

        _session.Issues.Count.ShouldBe(3);
        _session.Write(writer, writer.Root, "effective.ofType(dateTime)", "2024-02-15T11:05:00+01:00");
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","effectiveDateTime":"2024-02-15T11:05:00+01:00"}""");
    }

    [Theory]
    [InlineData("code", "CodeableConcept", """{"text":"a","text":"b"}""", null)]
    [InlineData("code", "CodeableConcept", """{"coding":[{"code":"a","code":"b"}]}""", null)]
    [InlineData("status", "code", "\"final\"", """{"id":"a","id":"b"}""")]
    public void GivenObjectWithDuplicateMembers_WhenSet_ThenSchemaIssueAndLaterWritesSucceed(string path, string fhirType, string value, string? element)
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, path), fhirType, JsonNode.Parse(value)!, element is null ? null : JsonNode.Parse(element)!.AsObject()).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        _session.Write(writer, writer.Root, "code.text", "BP");
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","code":{"text":"BP"}}""");
    }
}
