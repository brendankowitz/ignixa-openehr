// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// DV_BOOLEAN and FHIR boolean (IG mapping <c>dv-boolean-to-boolean</c>). The literal pairs mirror the
/// RI fixtures <c>01-smoker</c> (true) and <c>02-false</c> (false) at the pinned RI commit.
/// </summary>
public class DataTypeConverterBooleanTests
{
    private const string BooleanValueRow = "dv-boolean-to-boolean#dv-boolean.value";

    private readonly DataTypeConverter _converter = new();

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void GivenDvBoolean_WhenToFhirBoolean_ThenLosslessR4JsonBoolean(bool value, string expectedJson)
    {
        var result = _converter.ToFhir(new DvBoolean { Value = value }, "boolean", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        result.Value.ShouldNotBeNull();
        result.Value.FhirType.ShouldBe("boolean");
        result.Value.FhirVersion.ShouldBe(FhirVersion.R4);
        result.Value.Value.ToJsonString().ShouldBe(expectedJson);
        result.Value.PrimitiveElement.ShouldBeNull();
    }

    [Fact]
    public void GivenR5Options_WhenToFhirBoolean_ThenValueIsStampedR5WithSameJson()
    {
        var options = ConversionOptions.Default with { FhirVersion = FhirVersion.R5 };

        var result = _converter.ToFhir(new DvBoolean { Value = true }, "boolean", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldNotBeNull();
        result.Value.FhirVersion.ShouldBe(FhirVersion.R5);
        result.Value.Value.ToJsonString().ShouldBe("true");
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void GivenFhirBoolean_WhenToOpenEhrDvBoolean_ThenLosslessTypedDvBoolean(string json, bool expected)
    {
        var source = new FhirValue("boolean", FhirVersion.R4, JsonNode.Parse(json)!, primitiveElement: null);

        var result = _converter.ToOpenEhr(source, "DV_BOOLEAN", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        result.Value.ShouldBeOfType<DvBoolean>().Value.ShouldBe(expected);
    }

    [Fact]
    public void GivenR5FhirBoolean_WhenToOpenEhrDvBoolean_ThenLossless()
    {
        var source = new FhirValue("boolean", FhirVersion.R5, JsonValue.Create(true), primitiveElement: null);

        var result = _converter.ToOpenEhr(source, "DV_BOOLEAN", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvBoolean>().Value.ShouldBeTrue();
    }

    [Fact]
    public void GivenFhirBooleanWithEmptyPrimitiveElement_WhenToOpenEhr_ThenLossless()
    {
        var source = new FhirValue("boolean", FhirVersion.R4, JsonValue.Create(true), []);

        var result = _converter.ToOpenEhr(source, "DV_BOOLEAN", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFhirBooleanWithIdAndExtension_WhenToOpenEhr_ThenLossyWithOneWarningPerUncarriedElement()
    {
        var element = JsonNode.Parse("""{"id":"b1","extension":[{"url":"http://example.org/x","valueString":"y"}]}""")!.AsObject();
        var source = new FhirValue("boolean", FhirVersion.R4, JsonValue.Create(false), element);

        var result = _converter.ToOpenEhr(source, "DV_BOOLEAN", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Value.ShouldBeOfType<DvBoolean>().Value.ShouldBeFalse();
        result.Issues.Select(i => i.Path).ShouldBe(["boolean.id", "boolean.extension"]);
        result.Issues.ShouldAllBe(i => i.Severity == ConversionIssueSeverity.Warning && i.LedgerRow == null);
    }

    [Theory]
    [InlineData("\"true\"", "String")]
    [InlineData("1", "Number")]
    [InlineData("{\"value\":true}", "Object")]
    [InlineData("[true]", "Array")]
    public void GivenFhirBooleanWithNonBooleanJson_WhenToOpenEhr_ThenUnmappedWithFatalIssueAtBooleanRow(string json, string kind)
    {
        var source = new FhirValue("boolean", FhirVersion.R4, JsonNode.Parse(json)!, primitiveElement: null);

        var result = _converter.ToOpenEhr(source, "DV_BOOLEAN", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Value.ShouldBeNull();
        var issue = result.Issues.ShouldHaveSingleItem();
        issue.Path.ShouldBe("boolean");
        issue.Severity.ShouldBe(ConversionIssueSeverity.Fatal);
        issue.LedgerRow.ShouldBe(BooleanValueRow);
        issue.Message.ShouldBe($"FHIR boolean must be a JSON boolean but was {kind}.");
    }
}
