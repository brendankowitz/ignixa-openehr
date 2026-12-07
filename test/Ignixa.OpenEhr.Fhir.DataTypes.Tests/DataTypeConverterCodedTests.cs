// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// CODE_PHRASE, DV_CODED_TEXT and TERM_MAPPING against Coding and CodeableConcept (IG mappings
/// <c>code-phrase-to-coding</c>, <c>dv-coded-text-to-codeable-concept</c>, <c>term-mapping-to-coding</c>).
/// Tests named after a fixture mirror that RI fixture pair at the pinned RI commit, in the directions its
/// <c>.pairing.json</c> claims; a fixture's declared drops are asserted as issues rather than compared away.
/// </summary>
public class DataTypeConverterCodedTests
{
    private const string Snomed = "http://snomed.info/sct";
    private const string Loinc = "http://loinc.org";
    private const string Icd10 = "http://hl7.org/fhir/sid/icd-10";

    private const string CodePhraseRow = "code-phrase-to-coding#";
    private const string CodedTextRow = "dv-coded-text-to-codeable-concept#";
    private const string TermMappingRow = "term-mapping-to-coding#";

    private const string VersionRow = CodePhraseRow + "fhir:coding.version";
    private const string SystemAbsentRow = CodePhraseRow + "fhir:coding.system.absent";
    private const string DefiningCodeRow = CodedTextRow + "dv-coded-text.defining_code";
    private const string MappingsRow = CodedTextRow + "dv-coded-text.mappings";
    private const string WithMappingsRow = CodedTextRow + "dv-coded-text.defining_code.with-mappings";
    private const string ValueRow = CodedTextRow + "dv-coded-text.value";
    private const string TerminologyIdRow = CodePhraseRow + "code-phrase.terminology_id";
    private const string CodeStringRow = CodePhraseRow + "code-phrase.code_string";
    private const string PreferredTermRow = CodePhraseRow + "code-phrase.preferred_term";
    private const string MatchRow = TermMappingRow + "term-mapping.match";

    private const string AnemiaCodingJson = $$"""{"system":"{{Snomed}}","code":"271737000","display":"Anemia"}""";
    private const string Icd10CodingJson = $$"""{"system":"{{Icd10}}","code":"D64.9","display":"Anaemia, unspecified"}""";
    private const string Icd10UserSelectedJson = $$"""{"system":"{{Icd10}}","code":"D64.9","display":"Anaemia, unspecified","userSelected":true}""";
    private const string AnemiaUserSelectedJson = $$"""{"system":"{{Snomed}}","code":"271737000","display":"Anemia","userSelected":true}""";

    private readonly DataTypeConverter _converter = new();

    // ── CODE_PHRASE ↔ Coding ─────────────────────────────────────────────────

    [Fact]
    public void GivenSnomedConceptFixture01_WhenToFhirCoding_ThenLosslessCoding()
    {
        var result = _converter.ToFhir(Phrase(Snomed, "271737000", "Anemia"), "Coding", ConversionOptions.Default);

        result.ShouldBeLossless("Coding", AnemiaCodingJson);
        result.Value!.PrimitiveElement.ShouldBeNull();
    }

    [Fact]
    public void GivenSnomedConceptFixture01_WhenToOpenEhrCodePhrase_ThenLosslessCodePhrase()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", AnemiaCodingJson), "CODE_PHRASE", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), Snomed, "271737000", "Anemia");
    }

    [Fact]
    public void GivenVersionedSystemFixture02_WhenToFhirCoding_ThenLosslessCodingWithoutVersion()
    {
        var result = _converter.ToFhir(Phrase(Loinc, "718-7", "Hemoglobin [Mass/volume] in Blood"), "Coding", ConversionOptions.Default);

        result.ShouldBeLossless("Coding", $$"""{"system":"{{Loinc}}","code":"718-7","display":"Hemoglobin [Mass/volume] in Blood"}""");
    }

    [Fact]
    public void GivenVersionedSystemFixture02_WhenToOpenEhrCodePhrase_ThenVersionIsReportedAndNotCarried()
    {
        var source = FhirOf("Coding", $$"""{"system":"{{Loinc}}","version":"2.77","code":"718-7","display":"Hemoglobin [Mass/volume] in Blood"}""");

        var result = _converter.ToOpenEhr(source, "CODE_PHRASE", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Coding.version", VersionRow));
        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), Loinc, "718-7", "Hemoglobin [Mass/volume] in Blood");
    }

    [Fact]
    public void GivenNoSystemFixture03_WhenToOpenEhrCodePhrase_ThenUnknownPlaceholderIsReported()
    {
        var source = FhirOf("Coding", """{"code":"PROC123","display":"Local procedure 123"}""");

        var result = _converter.ToOpenEhr(source, "CODE_PHRASE", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Coding.system[absent]", SystemAbsentRow));
        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), "unknown", "PROC123", "Local procedure 123");
    }

    [Fact]
    public void GivenRefuseAbsentSystemPolicy_WhenToOpenEhrCodingWithoutSystem_ThenUnmapped()
    {
        var options = ConversionOptions.Default with { AbsentCodingSystem = AbsentCodingSystemPolicy.Refuse };

        var result = _converter.ToOpenEhr(FhirOf("Coding", """{"code":"PROC123"}"""), "CODE_PHRASE", options);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Coding.system[absent]", SystemAbsentRow));
    }

    [Fact]
    public void GivenWhitespaceCodeFixture04_WhenToFhirCoding_ThenUnmappedAtWhitespaceRow()
    {
        var source = Phrase("http://example.org/facility/1111/local-procedure-codes", " PROC 123 ", "Local procedure 123");

        var result = _converter.ToFhir(source, "Coding", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CODE_PHRASE.code_string[whitespace]", CodePhraseRow + "code-phrase.code_string.whitespace"));
    }

    [Theory]
    [InlineData("PROC  123")]
    [InlineData("PROC\t123")]
    [InlineData("")]
    public void GivenCodeStringFhirCannotHold_WhenToFhirCoding_ThenUnmapped(string code)
    {
        var result = _converter.ToFhir(Phrase(Snomed, code), "Coding", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CODE_PHRASE.code_string[whitespace]", CodePhraseRow + "code-phrase.code_string.whitespace"));
    }

    [Theory]
    [InlineData(TerminologyIdVersionFormat.Pipe, "http://loinc.org|2.77")]
    [InlineData(TerminologyIdVersionFormat.Parenthetical, "http://loinc.org (2.77)")]
    [InlineData(TerminologyIdVersionFormat.Hash, "http://loinc.org#2.77")]
    public void GivenVersionJoinPolicy_WhenToOpenEhrVersionedCoding_ThenVersionIsJoinedLosslessly(TerminologyIdVersionFormat format, string terminologyId)
    {
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = format };
        var source = FhirOf("Coding", $$"""{"system":"{{Loinc}}","version":"2.77","code":"718-7"}""");

        var result = _converter.ToOpenEhr(source, "CODE_PHRASE", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), terminologyId, "718-7", preferredTerm: null);
    }

    [Theory]
    [InlineData(TerminologyIdVersionFormat.Pipe, "http://loinc.org", "2|77")]
    [InlineData(TerminologyIdVersionFormat.Parenthetical, "http://loinc.org (legacy)", "2.77")]
    [InlineData(TerminologyIdVersionFormat.Hash, "http://loinc.org", "2#77")]
    public void GivenVersionJoinThatDoesNotSplitBack_WhenToOpenEhrVersionedCoding_ThenUnmappedRatherThanCorruptingThePair(TerminologyIdVersionFormat format, string system, string version)
    {
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = format };
        var source = FhirOf("Coding", $$"""{"system":"{{system}}","version":"{{version}}","code":"718-7"}""");

        var result = _converter.ToOpenEhr(source, "CODE_PHRASE", options);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Coding.version", VersionRow));
    }

    [Theory]
    [InlineData(TerminologyIdVersionFormat.Pipe, "http://loinc.org|legacy", "2.77", "http://loinc.org|legacy|2.77")]
    [InlineData(TerminologyIdVersionFormat.Parenthetical, "http://loinc.org [legacy]", "2 (77)", "http://loinc.org [legacy] (2 (77))")]
    [InlineData(TerminologyIdVersionFormat.Hash, "http://loinc.org#legacy", "2.77", "http://loinc.org#legacy#2.77")]
    public void GivenDelimiterBearingPairThatSplitsBackExactly_WhenToOpenEhrVersionedCoding_ThenVersionIsStillJoinedLosslessly(TerminologyIdVersionFormat format, string system, string version, string terminologyId)
    {
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = format };
        var source = FhirOf("Coding", $$"""{"system":"{{system}}","version":"{{version}}","code":"718-7"}""");

        var result = _converter.ToOpenEhr(source, "CODE_PHRASE", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), terminologyId, "718-7", preferredTerm: null);
    }

    [Theory]
    [InlineData(TerminologyIdVersionFormat.Pipe, "http://loinc.org|2.77")]
    [InlineData(TerminologyIdVersionFormat.Parenthetical, "http://loinc.org (2.77)")]
    [InlineData(TerminologyIdVersionFormat.Hash, "http://loinc.org#2.77")]
    public void GivenVersionJoinPolicy_WhenToFhirJoinedTerminologyId_ThenSystemAndVersionAreSplit(TerminologyIdVersionFormat format, string terminologyId)
    {
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = format };

        var result = _converter.ToFhir(Phrase(terminologyId, "718-7"), "Coding", options);

        result.ShouldBeLossless("Coding", $$"""{"system":"{{Loinc}}","version":"2.77","code":"718-7"}""");
    }

    [Fact]
    public void GivenDefaultPolicy_WhenToFhirPipeLikeTerminologyId_ThenTerminologyIdIsOpaque()
    {
        var result = _converter.ToFhir(Phrase("http://loinc.org|2.77", "718-7"), "Coding", ConversionOptions.Default);

        result.ShouldBeLossless("Coding", """{"system":"http://loinc.org|2.77","code":"718-7"}""");
    }

    [Fact]
    public void GivenCodePhraseWithoutTerminologyId_WhenToFhirCoding_ThenUnmappedWithoutThrowing()
    {
        var result = _converter.ToFhir(new CodePhrase { CodeString = "x" }, "Coding", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CODE_PHRASE.terminology_id", CodePhraseRow + "code-phrase.terminology_id"));
    }

    [Fact]
    public void GivenCodePhraseWithoutCodeString_WhenToFhirCoding_ThenUnmappedWithoutThrowing()
    {
        var result = _converter.ToFhir(new CodePhrase { TerminologyId = new TerminologyId { Value = Snomed } }, "Coding", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CODE_PHRASE.code_string", CodePhraseRow + "code-phrase.code_string"));
    }

    [Fact]
    public void GivenCodingWithoutCode_WhenToOpenEhrCodePhrase_ThenUnmappedAtCodeAbsent()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", $$"""{"system":"{{Snomed}}","display":"Anemia"}"""), "CODE_PHRASE", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Coding.code[absent]", CodePhraseRow + "code-phrase.code_string"));
    }

    [Theory]
    [InlineData("""{"system":"http://snomed.info/sct","code":42}""", "Coding.code", CodePhraseRow + "code-phrase.code_string")]
    [InlineData("""{"system":7,"code":"x"}""", "Coding.system", CodePhraseRow + "code-phrase.terminology_id")]
    [InlineData("""{"system":"http://snomed.info/sct","code":"x","display":false}""", "Coding.display", CodePhraseRow + "code-phrase.preferred_term")]
    [InlineData("""["not","an","object"]""", "Coding", null)]
    public void GivenMalformedCoding_WhenToOpenEhrCodePhrase_ThenUnmappedWithoutThrowing(string json, string path, string? row)
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", json), "CODE_PHRASE", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, row));
    }

    [Fact]
    public void GivenCodingWithMembersCodePhraseCannotHold_WhenToOpenEhrCodePhrase_ThenEachIsReported()
    {
        var source = FhirOf("Coding", $$"""{"id":"c1","system":"{{Snomed}}","code":"271737000","userSelected":true}""");

        var result = _converter.ToOpenEhr(source, "CODE_PHRASE", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Coding.id", null), Warning("Coding.userSelected", null));
        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), Snomed, "271737000", preferredTerm: null);
    }

    // ── DV_CODED_TEXT ↔ CodeableConcept ──────────────────────────────────────

    [Fact]
    public void GivenSimpleConceptFixture01_WhenToFhirCodeableConcept_ThenLossless()
    {
        var result = _converter.ToFhir(Coded("Anemia", Phrase(Snomed, "271737000", "Anemia")), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossless("CodeableConcept", $$"""{"coding":[{{AnemiaCodingJson}}],"text":"Anemia"}""");
    }

    [Fact]
    public void GivenSimpleConceptFixture01_WhenToOpenEhrDvCodedText_ThenLossless()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{{AnemiaCodingJson}}],"text":"Anemia"}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("Anemia");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Snomed, "271737000", "Anemia");
        dv.Mappings.ShouldBeNull();
    }

    [Fact]
    public void GivenTermMappingsFixture02_WhenToFhirCodeableConcept_ThenMatchAndPurposeAreReported()
    {
        var source = Coded("Anemia, unspecified", Phrase(Snomed, "271737000", "Anemia"));
        source.Mappings =
        [
            new TermMapping
            {
                Match = '=',
                Purpose = Coded("reimbursement", Phrase("openehr", "670")),
                Target = Phrase(Icd10, "D64.9", "Anaemia, unspecified"),
            },
        ];

        var result = _converter.ToFhir(source, "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossy("CodeableConcept", $$"""{"coding":[{{AnemiaCodingJson}},{{Icd10CodingJson}}],"text":"Anemia, unspecified"}""");
        result.ShouldHaveIssues(
            Warning("DV_CODED_TEXT.defining_code[with-mappings]", WithMappingsRow),
            Warning("DV_CODED_TEXT.mappings.match", MappingsRow),
            Warning("DV_CODED_TEXT.mappings.purpose", MappingsRow));
    }

    [Fact]
    public void GivenSingleCoding_WhenToFhirCodeableConcept_ThenNoWithMappingsWarning()
    {
        var result = _converter.ToFhir(Coded("Anemia", Phrase(Snomed, "271737000", "Anemia")), "CodeableConcept", ConversionOptions.Default);

        result.Issues.ShouldNotContain(i => i.LedgerRow == WithMappingsRow);
    }

    [Fact]
    public void GivenUserSelectedFixture03_WhenToOpenEhrDvCodedText_ThenUserSelectedCodingDefinesAndOthersMapWithUnknownMatch()
    {
        var result = _converter.ToOpenEhr(UserSelectedFixture03(), "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(
            Warning("CodeableConcept.coding.userSelected", DefiningCodeRow),
            Warning("TERM_MAPPING.match", MatchRow));
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("Anaemia, unspecified");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Icd10, "D64.9", "Anaemia, unspecified");
        var mapping = dv.Mappings.ShouldHaveSingleItem();
        mapping.Match.ShouldBe('?');
        mapping.Purpose.ShouldBeNull();
        ShouldBePhrase(mapping.Target.ShouldNotBeNull(), Snomed, "271737000", "Anemia");
    }

    [Fact]
    public void GivenTemplatePinnedTerminology_WhenToOpenEhrDvCodedText_ThenPinnedCodingDefinesAheadOfUserSelected()
    {
        var options = ConversionOptions.Default with { TemplateTerminologyId = Snomed };

        var result = _converter.ToOpenEhr(UserSelectedFixture03(), "DV_CODED_TEXT", options);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Snomed, "271737000", "Anemia");
        ShouldBePhrase(dv.Mappings.ShouldHaveSingleItem().Target.ShouldNotBeNull(), Icd10, "D64.9", "Anaemia, unspecified");
    }

    [Fact]
    public void GivenTemplatePinnedTerminologyNoCodingUses_WhenToOpenEhrDvCodedText_ThenUserSelectedStillDefines()
    {
        var options = ConversionOptions.Default with { TemplateTerminologyId = "http://example.org/other" };

        var result = _converter.ToOpenEhr(UserSelectedFixture03(), "DV_CODED_TEXT", options);

        ShouldBePhrase(result.Value.ShouldBeOfType<DvCodedText>().DefiningCode.ShouldNotBeNull(), Icd10, "D64.9", "Anaemia, unspecified");
    }

    [Fact]
    public void GivenNoUserSelectedAndNoPin_WhenToOpenEhrDvCodedText_ThenFirstCodingDefines()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{{Icd10CodingJson}},{{AnemiaCodingJson}}]}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldHaveIssues(
            Warning("CodeableConcept.coding[unmarked]", WithMappingsRow),
            Warning("TERM_MAPPING.match", MatchRow));
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("Anaemia, unspecified");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Icd10, "D64.9", "Anaemia, unspecified");
        ShouldBePhrase(dv.Mappings.ShouldHaveSingleItem().Target.ShouldNotBeNull(), Snomed, "271737000", "Anemia");
    }

    [Fact]
    public void GivenSeveralUserSelected_WhenToOpenEhrDvCodedText_ThenFirstCodingOverallDefinesNotFirstSelected()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Loinc}}","code":"718-7","display":"Hemoglobin","userSelected":false},{{Icd10UserSelectedJson}},{{AnemiaUserSelectedJson}}]}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldHaveIssues(
            Warning("CodeableConcept.coding.userSelected", DefiningCodeRow),
            Warning("CodeableConcept.coding[unmarked]", WithMappingsRow),
            Warning("TERM_MAPPING.match", MatchRow),
            Warning("TERM_MAPPING.match", MatchRow));
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Loinc, "718-7", "Hemoglobin");
        dv.Mappings.ShouldNotBeNull().Count.ShouldBe(2);
    }

    [Fact]
    public void GivenTemplatePin_WhenToOpenEhrDvCodedTextWithoutUserSelected_ThenNoUnmarkedWarning()
    {
        var options = ConversionOptions.Default with { TemplateTerminologyId = Snomed };
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{{Icd10CodingJson}},{{AnemiaCodingJson}}]}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", options);

        result.ShouldHaveIssues(Warning("TERM_MAPPING.match", MatchRow));
        ShouldBePhrase(result.Value.ShouldBeOfType<DvCodedText>().DefiningCode.ShouldNotBeNull(), Snomed, "271737000", "Anemia");
    }

    [Fact]
    public void GivenVersionedCodingFixture04_WhenToOpenEhrDvCodedText_ThenVersionAndUserSelectedAreReported()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Loinc}}","version":"2.77","code":"718-7","display":"Hemoglobin [Mass/volume] in Blood","userSelected":true}],"text":"Hemoglobin"}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(
            Warning("CodeableConcept.coding.userSelected", DefiningCodeRow),
            Warning("Coding.version", VersionRow));
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("Hemoglobin");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Loinc, "718-7", "Hemoglobin [Mass/volume] in Blood");
        dv.Mappings.ShouldBeNull();
    }

    [Fact]
    public void GivenCodeableConceptWithDisplayButNoText_WhenToOpenEhrDvCodedText_ThenValueIsTheDisplayLosslessly()
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", $$"""{"coding":[{{AnemiaCodingJson}}]}"""), "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvCodedText>().Value.ShouldBe("Anemia");
    }

    [Fact]
    public void GivenCodeableConceptWithOnlyACode_WhenToOpenEhrDvCodedText_ThenRawCodeRubricIsReported()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Snomed}}","code":"271737000"}]}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("CodeableConcept.text[absent]", ValueRow));
        result.Value.ShouldBeOfType<DvCodedText>().Value.ShouldBe("271737000");
    }

    [Fact]
    public void GivenCodingWithOnlyACode_WhenToOpenEhrDvCodedText_ThenRawCodeRubricIsReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", $$"""{"system":"{{Snomed}}","code":"271737000"}"""), "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Coding.display[absent]", ValueRow));
        result.Value.ShouldBeOfType<DvCodedText>().Value.ShouldBe("271737000");
    }

    [Theory]
    [InlineData("""{"text":"Anemia"}""")]
    [InlineData("""{"coding":[],"text":"Anemia"}""")]
    public void GivenTextOnlyCodeableConcept_WhenToOpenEhrDvCodedText_ThenUnmappedAtCodingAbsent(string json)
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", json), "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CodeableConcept.coding[absent]", DefiningCodeRow));
    }

    [Fact]
    public void GivenMappedCodingWithoutCode_WhenToOpenEhrDvCodedText_ThenUnmappedRatherThanDroppingIt()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{{AnemiaCodingJson}},{"system":"{{Icd10}}"}]}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Warning("CodeableConcept.coding[unmarked]", WithMappingsRow),
            Fatal("CodeableConcept.coding", MappingsRow),
            Fatal("Coding.code[absent]", CodePhraseRow + "code-phrase.code_string"));
    }

    [Fact]
    public void GivenDefiningCodingWithoutCode_WhenToOpenEhrDvCodedText_ThenUnmapped()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"system":"{{Snomed}}","display":"Anemia"}]}""");

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Fatal("CodeableConcept.coding", DefiningCodeRow),
            Fatal("Coding.code[absent]", CodePhraseRow + "code-phrase.code_string"));
    }

    [Theory]
    [InlineData("""{"coding":{"code":"x"}}""", "CodeableConcept.coding")]
    [InlineData("""{"coding":["x"]}""", "CodeableConcept.coding")]
    [InlineData("""{"coding":[{"system":"s","code":"x","userSelected":"yes"}]}""", "Coding.userSelected")]
    [InlineData("""{"coding":[{"system":"s","code":"x"}],"text":3}""", "CodeableConcept.text")]
    [InlineData("""42""", "CodeableConcept")]
    public void GivenMalformedCodeableConcept_WhenToOpenEhrDvCodedText_ThenUnmappedWithoutThrowing(string json, string fatalPath)
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", json), "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == fatalPath && i.Severity == ConversionIssueSeverity.Fatal);
    }

    [Fact]
    public void GivenDefiningCodeFhirCannotHold_WhenToFhirCodeableConcept_ThenUnmappedRatherThanTextOnly()
    {
        var result = _converter.ToFhir(Coded("Local", Phrase(Snomed, "a  b")), "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Fatal("DV_CODED_TEXT.defining_code", DefiningCodeRow),
            Fatal("CODE_PHRASE.code_string[whitespace]", CodePhraseRow + "code-phrase.code_string.whitespace"));
    }

    [Fact]
    public void GivenMissingDefiningCode_WhenToFhirCodeableConcept_ThenUnmappedWithoutThrowing()
    {
        var result = _converter.ToFhir(new DvCodedText { Value = "Anemia" }, "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code", DefiningCodeRow));
    }

    [Fact]
    public void GivenMappingWithoutTarget_WhenToFhirCodeableConcept_ThenUnmappedRatherThanDroppingIt()
    {
        var source = Coded("Anemia", Phrase(Snomed, "271737000"));
        source.Mappings = [new TermMapping { Match = '=' }];

        var result = _converter.ToFhir(source, "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Warning("DV_CODED_TEXT.mappings.match", MappingsRow),
            Fatal("DV_CODED_TEXT.mappings.target", MappingsRow));
    }

    [Fact]
    public void GivenCodedTextWithTextAttributes_WhenToFhirCodeableConcept_ThenEachUncarriedAttributeIsReported()
    {
        var source = Coded("Anemia", Phrase(Snomed, "271737000"));
        source.Language = Phrase("ISO_639-1", "en");
        source.Formatting = "plain";

        var result = _converter.ToFhir(source, "CodeableConcept", ConversionOptions.Default);

        result.ShouldBeLossy("CodeableConcept", $$"""{"coding":[{"system":"{{Snomed}}","code":"271737000"}],"text":"Anemia"}""");
        result.ShouldHaveIssues(Warning("DV_CODED_TEXT.language", null), Warning("DV_CODED_TEXT.formatting", null));
    }

    [Fact]
    public void GivenDvCodedText_WhenToFhirString_ThenUnmappedRatherThanDroppingTheCode()
    {
        var result = _converter.ToFhir(Coded("Anemia", Phrase(Snomed, "271737000")), "string", ConversionOptions.Default);

        result.ShouldBeUnmapped();
    }

    // ── DV_CODED_TEXT ↔ bare Coding ──────────────────────────────────────────

    [Fact]
    public void GivenValueEqualToRubric_WhenToFhirCoding_ThenLosslessCodingWithDisplay()
    {
        var result = _converter.ToFhir(Coded("Anemia", Phrase(Snomed, "271737000", "Anemia")), "Coding", ConversionOptions.Default);

        result.ShouldBeLossless("Coding", AnemiaCodingJson);
    }

    [Fact]
    public void GivenNoPreferredTerm_WhenToFhirCoding_ThenValueIsTheDisplay()
    {
        var result = _converter.ToFhir(Coded("Anemia", Phrase(Snomed, "271737000")), "Coding", ConversionOptions.Default);

        result.ShouldBeLossless("Coding", AnemiaCodingJson);
    }

    [Fact]
    public void GivenValueDifferentFromRubric_WhenToFhirCoding_ThenValueIsReportedAndMappingsDropped()
    {
        var source = Coded("Anemia, unspecified", Phrase(Snomed, "271737000", "Anemia"));
        source.Mappings = [new TermMapping { Match = '=', Target = Phrase(Icd10, "D64.9") }];

        var result = _converter.ToFhir(source, "Coding", ConversionOptions.Default);

        result.ShouldBeLossy("Coding", AnemiaCodingJson);
        result.ShouldHaveIssues(
            Warning("DV_CODED_TEXT.value", CodedTextRow + "dv-coded-text.value"),
            Warning("DV_CODED_TEXT.mappings", MappingsRow));
    }

    [Fact]
    public void GivenCoding_WhenToOpenEhrDvCodedText_ThenDisplayIsTheValue()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", AnemiaCodingJson), "DV_CODED_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("Anemia");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), Snomed, "271737000", "Anemia");
    }

    // ── Coding / CodeableConcept → DV_TEXT ───────────────────────────────────

    [Fact]
    public void GivenCoding_WhenToOpenEhrDvText_ThenDisplayIsTheTextAndSystemAndCodeAreReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", AnemiaCodingJson), "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Coding.system", TerminologyIdRow), Warning("Coding.code", CodeStringRow));
        result.Value.ShouldBeOfType<DvText>().Value.ShouldBe("Anemia");
    }

    [Fact]
    public void GivenCodingWithoutSystemOrCode_WhenToOpenEhrDvText_ThenDisplayIsTheTextWithTheAbsenceReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", """{"display":"Anemia"}"""), "DV_TEXT", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Coding.system[absent]", SystemAbsentRow));
        result.Value.ShouldBeOfType<DvText>().Value.ShouldBe("Anemia");
    }

    [Fact]
    public void GivenCodingWithSystemButNoCode_WhenToOpenEhrDvText_ThenBothTheSystemAndTheMissingCodeAreReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", $$"""{"system":"{{Snomed}}","display":"Anemia"}"""), "DV_TEXT", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("Coding.system", TerminologyIdRow), Warning("Coding.code[absent]", CodeStringRow));
        result.Value.ShouldBeOfType<DvText>().Value.ShouldBe("Anemia");
    }

    [Fact]
    public void GivenCodingWithVersionAndUserSelected_WhenToOpenEhrDvText_ThenEachDroppedMemberIsReported()
    {
        var source = FhirOf("Coding", $$"""{"system":"{{Loinc}}","version":"2.77","code":"718-7","display":"Hemoglobin","userSelected":true}""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.ShouldHaveIssues(
            Warning("Coding.system", TerminologyIdRow),
            Warning("Coding.version", VersionRow),
            Warning("Coding.code", CodeStringRow),
            Warning("Coding.userSelected", DefiningCodeRow));
    }

    [Fact]
    public void GivenCodingWithoutDisplay_WhenToOpenEhrDvText_ThenUnmappedRatherThanTurningTheCodeIntoText()
    {
        var result = _converter.ToOpenEhr(FhirOf("Coding", $$"""{"system":"{{Snomed}}","code":"271737000"}"""), "DV_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == "Coding.display[absent]" && i.Severity == ConversionIssueSeverity.Fatal);
    }

    [Fact]
    public void GivenTextOnlyCodeableConcept_WhenToOpenEhrDvText_ThenTextIsKeptAndTheMissingCodingReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", """{"text":"Anemia"}"""), "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("CodeableConcept.coding[absent]", DefiningCodeRow));
        result.Value.ShouldBeOfType<DvText>().Value.ShouldBe("Anemia");
    }

    [Fact]
    public void GivenCodeableConceptWithText_WhenToOpenEhrDvText_ThenEveryCodingIsReportedAsNotCarried()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{{AnemiaCodingJson}},{{Icd10CodingJson}}],"text":"Anemia"}""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.ShouldHaveIssues(
            Warning("CodeableConcept.coding.system", TerminologyIdRow),
            Warning("CodeableConcept.coding.code", CodeStringRow),
            Warning("CodeableConcept.coding.system", TerminologyIdRow),
            Warning("CodeableConcept.coding.code", CodeStringRow),
            Warning("CodeableConcept.coding.display", PreferredTermRow));
        result.Value.ShouldBeOfType<DvText>().Value.ShouldBe("Anemia");
    }

    [Fact]
    public void GivenCodeableConceptWithoutText_WhenToOpenEhrDvText_ThenFirstDisplayIsTheText()
    {
        var source = FhirOf("CodeableConcept", $$"""{"coding":[{"display":"Anemia"}]}""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.ShouldHaveIssues(Warning("CodeableConcept.coding.system[absent]", SystemAbsentRow));
        result.Value.ShouldBeOfType<DvText>().Value.ShouldBe("Anemia");
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"coding":[{"system":"http://snomed.info/sct","code":"271737000"}]}""")]
    public void GivenCodeableConceptWithoutAnyText_WhenToOpenEhrDvText_ThenUnmapped(string json)
    {
        var result = _converter.ToOpenEhr(FhirOf("CodeableConcept", json), "DV_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == "CodeableConcept.text[absent]" && i.Severity == ConversionIssueSeverity.Fatal);
    }

    [Theory]
    [InlineData("Coding", """[]""")]
    [InlineData("Coding", """{"display":3}""")]
    [InlineData("CodeableConcept", """{"coding":"x","text":"t"}""")]
    [InlineData("CodeableConcept", """{"coding":[{"code":5}],"text":"t"}""")]
    public void GivenMalformedInput_WhenToOpenEhrDvText_ThenUnmappedWithoutThrowing(string type, string json)
    {
        var result = _converter.ToOpenEhr(FhirOf(type, json), "DV_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Severity == ConversionIssueSeverity.Fatal);
    }

    // ── TERM_MAPPING ↔ Coding ────────────────────────────────────────────────

    [Fact]
    public void GivenIcd10EquivalentFixture01_WhenToFhirCoding_ThenMatchIsReported()
    {
        var source = new TermMapping { Match = '=', Target = Phrase(Icd10, "D64.9", "Anaemia, unspecified") };

        var result = _converter.ToFhir(source, "Coding", ConversionOptions.Default);

        result.ShouldBeLossy("Coding", Icd10CodingJson);
        result.ShouldHaveIssues(Warning("TERM_MAPPING.match", MatchRow));
    }

    [Fact]
    public void GivenWithPurposeFixture02_WhenToFhirCoding_ThenMatchAndPurposeAreReported()
    {
        var source = new TermMapping
        {
            Match = '=',
            Purpose = Coded("reimbursement", Phrase("openehr", "670")),
            Target = Phrase(Icd10, "D64.9", "Anaemia, unspecified"),
        };

        var result = _converter.ToFhir(source, "Coding", ConversionOptions.Default);

        result.ShouldBeLossy("Coding", Icd10CodingJson);
        result.ShouldHaveIssues(Warning("TERM_MAPPING.match", MatchRow), Warning("TERM_MAPPING.purpose", TermMappingRow + "term-mapping.purpose"));
    }

    [Fact]
    public void GivenVersionedTargetFixture03_WhenToOpenEhrTermMapping_ThenUnknownMatchAndVersionAreReported()
    {
        var source = FhirOf("Coding", $$"""{"system":"{{Loinc}}","version":"2.77","code":"718-7","display":"Hemoglobin [Mass/volume] in Blood"}""");

        var result = _converter.ToOpenEhr(source, "TERM_MAPPING", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("TERM_MAPPING.match", MatchRow), Warning("Coding.version", VersionRow));
        var mapping = result.Value.ShouldBeOfType<TermMapping>();
        mapping.Match.ShouldBe('?');
        ShouldBePhrase(mapping.Target.ShouldNotBeNull(), Loinc, "718-7", "Hemoglobin [Mass/volume] in Blood");
    }

    [Fact]
    public void GivenTermMappingWithoutTarget_WhenToFhirCoding_ThenUnmapped()
    {
        var result = _converter.ToFhir(new TermMapping { Match = '=' }, "Coding", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Warning("TERM_MAPPING.match", MatchRow), Fatal("TERM_MAPPING.target", TermMappingRow + "term-mapping.target"));
    }

    // ── options ──────────────────────────────────────────────────────────────

    [Fact]
    public void GivenUndefinedPolicyValue_WhenSettingOptions_ThenThrowsArgumentOutOfRange()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ConversionOptions.Default with { TerminologyIdVersionFormat = (TerminologyIdVersionFormat)99 });
        Should.Throw<ArgumentOutOfRangeException>(() => ConversionOptions.Default with { AbsentCodingSystem = (AbsentCodingSystemPolicy)99 });
    }

    [Fact]
    public void GivenDefaultOptions_WhenReadingCodedPolicies_ThenDefaultsMatchTheReferenceImplementation()
    {
        ConversionOptions.Default.TerminologyIdVersionFormat.ShouldBe(TerminologyIdVersionFormat.None);
        ConversionOptions.Default.AbsentCodingSystem.ShouldBe(AbsentCodingSystemPolicy.Placeholder);
        ConversionOptions.Default.TemplateTerminologyId.ShouldBeNull();
    }

    private static FhirValue UserSelectedFixture03() =>
        FhirOf("CodeableConcept", $$"""{"coding":[{{AnemiaCodingJson}},{"system":"{{Icd10}}","code":"D64.9","display":"Anaemia, unspecified","userSelected":true}],"text":"Anaemia, unspecified"}""");

    private static CodePhrase Phrase(string terminologyId, string code, string? preferredTerm = null) =>
        new() { TerminologyId = new TerminologyId { Value = terminologyId }, CodeString = code, PreferredTerm = preferredTerm };

    private static DvCodedText Coded(string value, CodePhrase definingCode) => new() { Value = value, DefiningCode = definingCode };

    private static void ShouldBePhrase(CodePhrase phrase, string terminologyId, string code, string? preferredTerm)
    {
        phrase.TerminologyId.ShouldNotBeNull().Value.ShouldBe(terminologyId);
        phrase.CodeString.ShouldBe(code);
        phrase.PreferredTerm.ShouldBe(preferredTerm);
    }
}
