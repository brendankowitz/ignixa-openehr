// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>The dispatch seam: pairs with no implemented mapping are reported, never thrown.</summary>
public class DataTypeConverterDispatchTests
{
    private readonly DataTypeConverter _converter = new();

    [Fact]
    public void GivenRmTypeWithNoImplementedMapping_WhenToFhir_ThenUnmappedWithFatalIssueNamingRmType()
    {
        var result = _converter.ToFhir(new DvText { Value = "x" }, "integer", ConversionOptions.Default);

        AssertUnmapped(result, "DV_TEXT", "No mapping is implemented from DV_TEXT to FHIR 'integer'.");
    }

    [Fact]
    public void GivenDvBoolean_WhenToFhirTypeOtherThanBoolean_ThenUnmapped()
    {
        var result = _converter.ToFhir(new DvBoolean { Value = true }, "string", ConversionOptions.Default);

        AssertUnmapped(result, "DV_BOOLEAN", "No mapping is implemented from DV_BOOLEAN to FHIR 'string'.");
    }

    [Fact]
    public void GivenNonRmObject_WhenToFhir_ThenUnmappedWithFatalIssueNamingClrType()
    {
        var result = _converter.ToFhir(new Uri("http://example.org"), "uri", ConversionOptions.Default);

        AssertUnmapped(result, "System.Uri", "No mapping is implemented from System.Uri to FHIR 'uri'.");
    }

    [Fact]
    public void GivenFhirTypeWithNoImplementedMapping_WhenToOpenEhr_ThenUnmappedWithFatalIssueNamingFhirType()
    {
        var source = new FhirValue("string", FhirVersion.R4, JsonValue.Create("x"), primitiveElement: null);

        var result = _converter.ToOpenEhr(source, "DV_BOOLEAN", ConversionOptions.Default);

        AssertUnmapped(result, "string", "No mapping is implemented from FHIR 'string' to DV_BOOLEAN.");
    }

    [Fact]
    public void GivenFhirBoolean_WhenToOpenEhrRmTypeOtherThanDvBoolean_ThenUnmapped()
    {
        var source = new FhirValue("boolean", FhirVersion.R4, JsonValue.Create(true), primitiveElement: null);

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        AssertUnmapped(result, "boolean", "No mapping is implemented from FHIR 'boolean' to DV_TEXT.");
    }

    [Theory]
    [InlineData(FhirVersion.Stu3)]
    [InlineData(FhirVersion.R4B)]
    [InlineData(FhirVersion.R6)]
    [InlineData(FhirVersion.Unspecified)]
    public void GivenFhirValueOfUnsupportedVersion_WhenToOpenEhr_ThenUnmappedWithFatalIssue(FhirVersion version)
    {
        var source = new FhirValue("boolean", version, JsonValue.Create(true), primitiveElement: null);

        var result = _converter.ToOpenEhr(source, "DV_BOOLEAN", ConversionOptions.Default);

        AssertUnmapped(result, "boolean", $"FHIR version {version} is not supported; supported versions are R4 and R5.");
    }

    [Fact]
    public void GivenNullArguments_WhenConverting_ThenArgumentExceptionIsThrown()
    {
        var source = new FhirValue("boolean", FhirVersion.R4, JsonValue.Create(true), primitiveElement: null);

        Should.Throw<ArgumentNullException>(() => _converter.ToFhir(null!, "boolean", ConversionOptions.Default));
        Should.Throw<ArgumentException>(() => _converter.ToFhir(new DvBoolean(), " ", ConversionOptions.Default));
        Should.Throw<ArgumentNullException>(() => _converter.ToFhir(new DvBoolean(), "boolean", null!));
        Should.Throw<ArgumentNullException>(() => _converter.ToOpenEhr(null!, "DV_BOOLEAN", ConversionOptions.Default));
        Should.Throw<ArgumentException>(() => _converter.ToOpenEhr(source, "", ConversionOptions.Default));
        Should.Throw<ArgumentNullException>(() => _converter.ToOpenEhr(source, "DV_BOOLEAN", null!));
    }

    private static void AssertUnmapped<T>(ConversionResult<T> result, string path, string message)
        where T : class
    {
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Value.ShouldBeNull();
        var issue = result.Issues.ShouldHaveSingleItem();
        issue.Path.ShouldBe(path);
        issue.Severity.ShouldBe(ConversionIssueSeverity.Fatal);
        issue.LedgerRow.ShouldBeNull();
        issue.Message.ShouldBe(message);
    }
}
