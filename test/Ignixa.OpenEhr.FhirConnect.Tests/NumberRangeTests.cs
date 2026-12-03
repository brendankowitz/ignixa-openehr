// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Numbers the schema evaluator cannot handle (it reads every number as System.Decimal) never escape as exceptions.</summary>
public class NumberRangeTests
{
    [Theory]
    [InlineData("1e400")]
    [InlineData("-1e400")]
    [InlineData("79228162514264337593543950336")]
    [InlineData("0x1000000000000000000000000")]
    public void GivenNumberOutsideTheDecimalRangeInAStringField_WhenReading_ThenFatalInvalidValueAtTheScalar(string number)
    {
        var yaml = DocumentReading.ModelHeader.Replace("version: 1.0.0", $"version: {number}", StringComparison.Ordinal);

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/metadata/version", 5, 12));
    }

    [Fact]
    public void GivenDecimalMaxValue_WhenReading_ThenItIsAnExactNumber()
    {
        var document = SafeYamlReader.Read("f.yml", "v: 79228162514264337593543950335", new FhirConnectLoadOptions()).Document.ShouldNotBeNull();

        document.Root["v"]!.ToJsonString().ShouldBe("79228162514264337593543950335");
    }

    [Fact]
    public void GivenTreeTheSchemaEvaluatorCannotRead_WhenValidating_ThenAFatalViolationInsteadOfAnException()
    {
        // Built directly as JSON: the YAML reader never produces this number.
        var root = JsonNode.Parse("""
            {"grammar":"FHIRConnect/v1.0.0","type":"model","metadata":{"name":"x","version":1e400},"spec":{"system":"FHIR","version":"R4"}}
            """)!.AsObject();

        var violation = SchemaValidator.Validate(root, FhirConnectSchema.Model).ShouldHaveSingleItem();

        (violation.Code, violation.Pointer).ShouldBe((FhirConnectIssueCodes.Schema, string.Empty));
        violation.Message.ShouldStartWith("schema validation failed: FormatException");
    }

    [Fact]
    public void GivenDoubleOutsideTheDecimalRange_WhenValidating_ThenOverflowBecomesAFatalViolation()
    {
        var root = ValidHeader();
        root["metadata"]!["version"] = JsonValue.Create(1e300);

        var violation = SchemaValidator.Validate(root, FhirConnectSchema.Model).ShouldHaveSingleItem();

        violation.Message.ShouldStartWith("schema validation failed: OverflowException");
    }

    [Fact]
    public void GivenUnexpectedFailureInsideTheEvaluator_WhenValidating_ThenItPropagates()
    {
        // A defect (a CLR value no JSON reader produces), not a property of the file: it must not become a document issue.
        var root = ValidHeader();
        root["metadata"]!["version"] = JsonValue.Create(new IntPtr(1));

        Should.Throw<Exception>(() => SchemaValidator.Validate(root, FhirConnectSchema.Model))
            .ShouldNotBeOfType<FormatException>();
    }

    private static JsonObject ValidHeader() => JsonNode.Parse("""
        {"grammar":"FHIRConnect/v1.0.0","type":"model","metadata":{"name":"x","version":"1"},"spec":{"system":"FHIR","version":"R4"}}
        """)!.AsObject();
}
