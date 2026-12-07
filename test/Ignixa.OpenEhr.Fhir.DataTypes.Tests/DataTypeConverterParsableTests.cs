// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>DV_PARSABLE to FHIR <c>string</c> (IG mapping <c>dv-parsable-to-string</c>); outbound only.</summary>
public class DataTypeConverterParsableTests
{
    private const string Mapping = "dv-parsable-to-string#";

    private readonly DataTypeConverter _converter = new();

    private static CodePhrase Phrase(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    [Fact]
    public void GivenValueAndFormalism_WhenToFhir_ThenStringAndFormalismIsReported()
    {
        var dv = new DvParsable { Value = "NM_000059.3:c.274G>A", Formalism = "text/x-hgvs" };

        var result = _converter.ToFhir(dv, "string", ConversionOptions.Default);

        result.ShouldBeLossy("string", "\"NM_000059.3:c.274G>A\"");
        result.ShouldHaveIssues(Warning("DV_PARSABLE.formalism", Mapping + "dv-parsable.formalism"));
    }

    [Fact]
    public void GivenOnlyValue_WhenToFhir_ThenLosslessString()
    {
        var result = _converter.ToFhir(new DvParsable { Value = "{\"a\":1}" }, "string", ConversionOptions.Default);

        result.ShouldBeLossless("string", "\"{\\\"a\\\":1}\"");
    }

    [Fact]
    public void GivenLanguage_WhenToFhir_ThenLanguageExtensionAndTerminologyIsReported()
    {
        var dv = new DvParsable { Value = "x", Language = Phrase("ISO_639-1", "en") };

        var result = _converter.ToFhir(dv, "string", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("DV_PARSABLE.language.terminology_id", Mapping + "dv-parsable.language"));
        var element = result.Value.ShouldNotBeNull().PrimitiveElement.ShouldNotBeNull();
        element.ToJsonString().ShouldBe("""{"extension":[{"url":"http://hl7.org/fhir/StructureDefinition/language","valueCode":"en"}]}""");
    }

    [Fact]
    public void GivenCharset_WhenToFhir_ThenCharsetIsReported()
    {
        var dv = new DvParsable { Value = "x", Charset = Phrase("IANA_character-sets", "UTF-8") };

        var result = _converter.ToFhir(dv, "string", ConversionOptions.Default);

        result.ShouldBeLossy("string", "\"x\"");
        result.ShouldHaveIssues(Warning("DV_PARSABLE.charset", Mapping + "dv-parsable.charset"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GivenEmptyValue_WhenToFhir_ThenUnmapped(string? value)
    {
        var result = _converter.ToFhir(new DvParsable { Value = value }, "string", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_PARSABLE.value[empty]", Mapping + "dv-parsable.value.empty"));
    }

    [Fact]
    public void GivenNonStringTarget_WhenToFhir_ThenNoMapping()
    {
        _converter.ToFhir(new DvParsable { Value = "x" }, "markdown", ConversionOptions.Default).ShouldBeUnmapped();
    }

    [Fact]
    public void GivenStringToDvParsable_WhenToOpenEhr_ThenUnmappedWithoutThrowing()
    {
        var result = _converter.ToOpenEhr(FhirOf("string", "\"x\""), "DV_PARSABLE", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("string.value", Mapping + "dv-parsable.value"));
    }
}
