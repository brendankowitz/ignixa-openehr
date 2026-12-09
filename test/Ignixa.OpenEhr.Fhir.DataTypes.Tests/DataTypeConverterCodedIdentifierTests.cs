// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// DV_CODED_TEXT and plain DV_TEXT against the FHIR <c>Identifier</c>, for a template that models an identifier
/// as coded or free text. The IG has no row for these pairs: they are a local addition, so their issues cite no
/// ledger row (the raw-code rubric reuses the existing DV_CODED_TEXT.value row). DV_IDENTIFIER ↔ Identifier is
/// a different, IG-backed mapping and is not affected. Identifier → DV_TEXT is deliberately not mapped.
/// </summary>
public class DataTypeConverterCodedIdentifierTests
{
    private const string Accession = "http://lab.example.org/accession";
    private const string RubricRow = "dv-coded-text-to-codeable-concept#dv-coded-text.value";

    private readonly DataTypeConverter _converter = new();

    // ── DV_CODED_TEXT → Identifier ───────────────────────────────────────────

    [Fact]
    public void GivenCodedTextWhoseValueIsTheCode_WhenToFhirIdentifier_ThenLosslessSystemAndValue()
    {
        var source = Coded("A-2024-0042", Phrase(Accession, "A-2024-0042"));

        var result = _converter.ToFhir(source, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossless("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}""");
    }

    [Fact]
    public void GivenCodedTextWithoutValue_WhenToFhirIdentifier_ThenLossless()
    {
        var source = new DvCodedText { DefiningCode = Phrase(Accession, "A-2024-0042") };

        _converter.ToFhir(source, "Identifier", ConversionOptions.Default)
            .ShouldBeLossless("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}""");
    }

    [Fact]
    public void GivenNonUriTerminologyId_WhenToFhirIdentifier_ThenItIsTheSystemVerbatimAsForACoding()
    {
        var source = Coded("at0038", Phrase("local", "at0038"));

        _converter.ToFhir(source, "Identifier", ConversionOptions.Default)
            .ShouldBeLossless("Identifier", """{"system":"local","value":"at0038"}""");
    }

    [Fact]
    public void GivenDistinctValueAndPreferredTerm_WhenToFhirIdentifier_ThenEachDroppedTextIsItsOwnIssue()
    {
        var source = Coded("Accession A-2024-0042", Phrase(Accession, "A-2024-0042", "Accession number"));

        var result = _converter.ToFhir(source, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossy("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}""");
        result.ShouldHaveIssues(Warning("DV_CODED_TEXT.value", null), Warning("DV_CODED_TEXT.defining_code.preferred_term", null));
    }

    [Fact]
    public void GivenMappingsAndTextAttributes_WhenToFhirIdentifier_ThenEachIsReported()
    {
        var source = Coded("A-2024-0042", Phrase(Accession, "A-2024-0042"));
        source.Mappings = [new TermMapping { Match = '=', Target = Phrase("http://loinc.org", "LA1-1") }];
        source.Formatting = "plain";
        source.Language = Phrase("ISO_639-1", "en");

        var result = _converter.ToFhir(source, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossy("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}""");
        result.ShouldHaveIssues(
            Warning("DV_CODED_TEXT.mappings", null),
            Warning("DV_CODED_TEXT.formatting", null),
            Warning("DV_CODED_TEXT.language", null));
    }

    [Fact]
    public void GivenVersionedTerminologyId_WhenToFhirIdentifierWithPipeFormat_ThenSystemIsTheCodingSystemAndTheVersionDropIsReported()
    {
        var source = Coded("A-2024-0042", Phrase($"{Accession}|2024", "A-2024-0042"));
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = TerminologyIdVersionFormat.Pipe };

        var result = _converter.ToFhir(source, "Identifier", options);

        result.ShouldBeLossy("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}""");
        result.ShouldHaveIssues(Warning("DV_CODED_TEXT.defining_code.terminology_id[version]", null));
    }

    [Fact]
    public void GivenMissingDefiningCode_WhenToFhirIdentifier_ThenUnmapped()
    {
        var result = _converter.ToFhir(new DvCodedText { Value = "A-2024-0042" }, "Identifier", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenNoCodeString_WhenToFhirIdentifier_ThenUnmapped(string? code)
    {
        var source = new DvCodedText { Value = "x", DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = Accession }, CodeString = code } };

        var result = _converter.ToFhir(source, "Identifier", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code.code_string", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenNoTerminologyId_WhenToFhirIdentifier_ThenUnmappedRatherThanInventingASystem(string? terminologyId)
    {
        var source = new DvCodedText
        {
            Value = "A-2024-0042",
            DefiningCode = new CodePhrase { TerminologyId = terminologyId is null ? null : new TerminologyId { Value = terminologyId }, CodeString = "A-2024-0042" },
        };

        var result = _converter.ToFhir(source, "Identifier", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code.terminology_id", null));
    }

    [Fact]
    public void GivenVersionedTerminologyIdWithBlankSystem_WhenToFhirIdentifierWithPipeFormat_ThenUnmapped()
    {
        var source = Coded("A-2024-0042", Phrase(" |2024", "A-2024-0042"));
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = TerminologyIdVersionFormat.Pipe };

        var result = _converter.ToFhir(source, "Identifier", options);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code.terminology_id", null));
    }

    // ── DV_TEXT → Identifier ─────────────────────────────────────────────────

    [Fact]
    public void GivenPlainText_WhenToFhirIdentifier_ThenValueWithoutSystemAndTheMissingSystemIsReported()
    {
        var result = _converter.ToFhir(new DvText { Value = "A-2024-0042" }, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossy("Identifier", """{"value":"A-2024-0042"}""");
        result.ShouldHaveIssues(Warning("DV_TEXT[system-absent]", null));
    }

    [Fact]
    public void GivenPlainTextWithMappingsAndAttributes_WhenToFhirIdentifier_ThenEachIsReported()
    {
        var source = new DvText
        {
            Value = "A-2024-0042",
            Mappings = [new TermMapping { Match = '=', Target = Phrase(Accession, "A-2024-0042") }],
            Hyperlink = new DvUri { Value = "http://lab.example.org/A-2024-0042" },
            Encoding = Phrase("IANA_character-sets", "UTF-8"),
        };

        var result = _converter.ToFhir(source, "Identifier", ConversionOptions.Default);

        result.ShouldBeLossy("Identifier", """{"value":"A-2024-0042"}""");
        result.ShouldHaveIssues(
            Warning("DV_TEXT[system-absent]", null),
            Warning("DV_TEXT.mappings", null),
            Warning("DV_TEXT.hyperlink", null),
            Warning("DV_TEXT.encoding", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenNoText_WhenToFhirIdentifier_ThenUnmapped(string? text)
    {
        var result = _converter.ToFhir(new DvText { Value = text }, "Identifier", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_TEXT.value", null));
    }

    // ── Identifier → DV_CODED_TEXT ───────────────────────────────────────────

    [Fact]
    public void GivenIdentifierSystemWithFragment_WhenToOpenEhrDvCodedTextWithHashFormat_ThenUnmapped()
    {
        var source = FhirOf("Identifier", """{"system":"https://lab.example.org/ids#accession","value":"A-2024-0042"}""");
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = TerminologyIdVersionFormat.Hash };

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", options);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Identifier.system", null));
    }

    [Fact]
    public void GivenIdentifierSystemWithFragment_WhenRoundTrippedWithDefaults_ThenFragmentIsPreserved()
    {
        const string json = """{"system":"https://lab.example.org/ids#accession","value":"A-2024-0042"}""";
        var source = FhirOf("Identifier", json);

        var inbound = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);
        var codedText = inbound.Value.ShouldBeOfType<DvCodedText>();
        var outbound = _converter.ToFhir(codedText, "Identifier", ConversionOptions.Default);

        inbound.ShouldHaveIssues(Warning("Identifier.text[absent]", RubricRow));
        ShouldBePhrase(codedText.DefiningCode.ShouldNotBeNull(), "https://lab.example.org/ids#accession", "A-2024-0042");
        outbound.ShouldBeLossless("Identifier", json);
    }

    [Fact]
    public void GivenIdentifierWithSystemAndValue_WhenToOpenEhrDvCodedText_ThenActualSystemAndRawCodeRubricReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}"""), "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Identifier.text[absent]", RubricRow));
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("A-2024-0042");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Accession, "A-2024-0042");
    }

    [Fact]
    public void GivenPrimitiveCodeText_WhenToOpenEhrDvCodedText_ThenItIsTheValueLosslessly()
    {
        var options = ConversionOptions.Default with { PrimitiveCodeText = "Accession A-2024-0042" };

        var result = _converter.ToOpenEhr(FhirOf("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}"""), "DV_CODED_TEXT", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("Accession A-2024-0042");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Accession, "A-2024-0042");
    }

    [Fact]
    public void GivenSystemInTheDvIdentifierNamespace_WhenToOpenEhrDvCodedText_ThenSystemIsKeptVerbatim()
    {
        const string escaped = "http://openehr.org/identifier/Hospital%20A";
        var options = ConversionOptions.Default with { PrimitiveCodeText = "MRN" };

        var result = _converter.ToOpenEhr(FhirOf("Identifier", $$"""{"system":"{{escaped}}","value":"123"}"""), "DV_CODED_TEXT", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        ShouldBePhrase(result.Value.ShouldBeOfType<DvCodedText>().DefiningCode.ShouldNotBeNull(), escaped, "123");
    }

    [Fact]
    public void GivenIdentifierWithUseTypePeriodAssignerAndExtension_WhenToOpenEhrDvCodedText_ThenEachDroppedFieldIsReported()
    {
        var json = $$$"""
            {"extension":[{"url":"http://example.org/x","valueString":"y"}],"use":"official",
             "type":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/v2-0203","code":"ACSN"}]},
             "system":"{{{Accession}}}","value":"A-2024-0042","period":{"start":"2024-01-01"},
             "assigner":{"display":"Lab"}}
            """;
        var options = ConversionOptions.Default with { PrimitiveCodeText = "A-2024-0042" };

        var result = _converter.ToOpenEhr(FhirOf("Identifier", json), "DV_CODED_TEXT", options);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(
            Warning("Identifier.extension", null),
            Warning("Identifier.use", null),
            Warning("Identifier.type", null),
            Warning("Identifier.period", null),
            Warning("Identifier.assigner", null));
        ShouldBePhrase(result.Value.ShouldBeOfType<DvCodedText>().DefiningCode.ShouldNotBeNull(), Accession, "A-2024-0042");
    }

    [Theory]
    [InlineData("""{"value":"A-2024-0042"}""", "Identifier.system[absent]")]
    [InlineData("""{"system":"","value":"A-2024-0042"}""", "Identifier.system")]
    [InlineData("""{"system":" ","value":"A-2024-0042"}""", "Identifier.system")]
    [InlineData("""{"system":42,"value":"A-2024-0042"}""", "Identifier.system")]
    public void GivenNoUsableSystem_WhenToOpenEhrDvCodedText_ThenUnmappedWithoutAPlaceholder(string json, string path)
    {
        var result = _converter.ToOpenEhr(FhirOf("Identifier", json), "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, null));
    }

    [Fact]
    public void GivenNoSystemUnderThePlaceholderPolicy_WhenToOpenEhrDvCodedText_ThenStillUnmapped()
    {
        var options = ConversionOptions.Default with { AbsentCodingSystem = AbsentCodingSystemPolicy.Placeholder };

        var result = _converter.ToOpenEhr(FhirOf("Identifier", """{"value":"A-2024-0042"}"""), "DV_CODED_TEXT", options);

        result.ShouldBeUnmapped();
    }

    [Theory]
    [InlineData("""{"system":"http://lab.example.org/accession"}""", "Identifier.value[absent]")]
    [InlineData("""{"system":"http://lab.example.org/accession","value":""}""", "Identifier.value")]
    [InlineData("""{"system":"http://lab.example.org/accession","value":" "}""", "Identifier.value")]
    [InlineData("""{"system":"http://lab.example.org/accession","value":true}""", "Identifier.value")]
    public void GivenNoUsableValue_WhenToOpenEhrDvCodedText_ThenUnmapped(string json, string path)
    {
        var result = _converter.ToOpenEhr(FhirOf("Identifier", json), "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, null));
    }

    [Fact]
    public void GivenNonObjectIdentifier_WhenToOpenEhrDvCodedText_ThenUnmapped()
    {
        var result = _converter.ToOpenEhr(FhirOf("Identifier", "\"A-2024-0042\""), "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Identifier", null));
    }

    [Fact]
    public void GivenCodedText_WhenRoundTrippedThroughIdentifierWithItsText_ThenEveryFieldReturns()
    {
        var source = Coded("A-2024-0042", Phrase(Accession, "A-2024-0042"));
        var options = ConversionOptions.Default with { PrimitiveCodeText = "A-2024-0042" };

        var fhir = _converter.ToFhir(source, "Identifier", options).ShouldBeLossless("Identifier", $$"""{"system":"{{Accession}}","value":"A-2024-0042"}""");
        var back = _converter.ToOpenEhr(fhir, "DV_CODED_TEXT", options);

        back.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = back.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("A-2024-0042");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Accession, "A-2024-0042");
    }

    // ── Identifier → DV_TEXT: outbound only ──────────────────────────────────

    [Fact]
    public void GivenIdentifier_WhenToOpenEhrDvText_ThenUnmappedBecauseTheMappingIsOutboundOnly()
    {
        var result = _converter.ToOpenEhr(FhirOf("Identifier", """{"value":"A-2024-0042"}"""), "DV_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Identifier", null));
    }

    private static DvCodedText Coded(string value, CodePhrase definingCode) => new() { Value = value, DefiningCode = definingCode };

    private static CodePhrase Phrase(string terminologyId, string code, string? preferredTerm = null) =>
        new() { TerminologyId = new TerminologyId { Value = terminologyId }, CodeString = code, PreferredTerm = preferredTerm };

    private static void ShouldBePhrase(CodePhrase phrase, string terminologyId, string code)
    {
        phrase.TerminologyId.ShouldNotBeNull().Value.ShouldBe(terminologyId);
        phrase.CodeString.ShouldBe(code);
        phrase.PreferredTerm.ShouldBeNull();
    }
}
