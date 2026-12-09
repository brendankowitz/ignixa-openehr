// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// The FHIR primitive <c>code</c> against DV_CODED_TEXT and CODE_PHRASE, the mapping a KDS Laborbericht
/// <c>DiagnosticReport.status</c> needs. The IG has no row for it, so the mapping is a local addition: its
/// issues carry no ledger row (except the raw-code rubric, which reuses the existing DV_CODED_TEXT.value row),
/// and outbound it drops the terminology rather than reading it from the code.
/// </summary>
public class DataTypeConverterPrimitiveCodeTests
{
    private const string LocalTerminology = "local";
    private const string RubricRow = "dv-coded-text-to-codeable-concept#dv-coded-text.value";

    private static readonly ConversionOptions StatusOptions = ConversionOptions.Default with
    {
        TemplateTerminologyId = LocalTerminology,
    };

    private readonly DataTypeConverter _converter = new();

    // ── to FHIR: lossless only when the code alone was present ───────────────

    [Fact]
    public void GivenCodePhraseWithOnlyACode_WhenToFhirCode_ThenLosslessActualCodeString()
    {
        var result = _converter.ToFhir(new CodePhrase { CodeString = "at0038" }, "code", ConversionOptions.Default);

        var value = result.ShouldBeLossless("code", "\"at0038\"");
        value.FhirVersion.ShouldBe(FhirVersion.R4);
        value.PrimitiveElement.ShouldBeNull();
    }

    [Fact]
    public void GivenCodedTextWithOnlyACodeAndNoText_WhenToFhirCode_ThenLossless()
    {
        var source = new DvCodedText { DefiningCode = new CodePhrase { CodeString = "at0038" } };

        _converter.ToFhir(source, "code", ConversionOptions.Default).ShouldBeLossless("code", "\"at0038\"");
    }

    [Fact]
    public void GivenR5Options_WhenToFhirCode_ThenValueIsStampedR5()
    {
        var options = ConversionOptions.Default with { FhirVersion = FhirVersion.R5 };

        var value = _converter.ToFhir(new CodePhrase { CodeString = "at0038" }, "code", options).ShouldBeLossless("code", "\"at0038\"");

        value.FhirVersion.ShouldBe(FhirVersion.R5);
    }

    [Fact]
    public void GivenCodeStringWithSingleInnerSpaces_WhenToFhirCode_ThenKeptVerbatim()
    {
        _converter.ToFhir(new CodePhrase { CodeString = "not yet final" }, "code", ConversionOptions.Default)
            .ShouldBeLossless("code", "\"not yet final\"");
    }

    // ── to FHIR: every dropped field is its own issue ────────────────────────

    [Fact]
    public void GivenCodePhraseWithTerminologyAndPreferredTerm_WhenToFhirCode_ThenEachDropIsAnIssueAndCodeIsTheCodeString()
    {
        var source = Phrase("http://example.org/status", "final", "Final");

        var result = _converter.ToFhir(source, "code", ConversionOptions.Default);

        result.ShouldBeLossy("code", "\"final\"");
        result.ShouldHaveIssues(Warning("CODE_PHRASE.terminology_id", null), Warning("CODE_PHRASE.preferred_term", null));
    }

    [Fact]
    public void GivenCodePhraseWithOnlyTerminology_WhenToFhirCode_ThenOnlyTheTerminologyIsReported()
    {
        var result = _converter.ToFhir(Phrase(LocalTerminology, "at0038"), "code", ConversionOptions.Default);

        result.ShouldBeLossy("code", "\"at0038\"");
        result.ShouldHaveIssues(Warning("CODE_PHRASE.terminology_id", null));
    }

    [Fact]
    public void GivenCodePhraseWithOnlyPreferredTerm_WhenToFhirCode_ThenOnlyThePreferredTermIsReported()
    {
        var result = _converter.ToFhir(new CodePhrase { CodeString = "at0038", PreferredTerm = "final" }, "code", ConversionOptions.Default);

        result.ShouldBeLossy("code", "\"at0038\"");
        result.ShouldHaveIssues(Warning("CODE_PHRASE.preferred_term", null));
    }

    [Fact]
    public void GivenCodedTextWithTerminologyOwnTextAndPreferredTerm_WhenToFhirCode_ThenEachDropIsAnIssue()
    {
        var source = new DvCodedText { Value = "final result", DefiningCode = Phrase(LocalTerminology, "at0038", "final") };

        var result = _converter.ToFhir(source, "code", ConversionOptions.Default);

        result.ShouldBeLossy("code", "\"at0038\"");
        result.ShouldHaveIssues(
            Warning("DV_CODED_TEXT.defining_code.terminology_id", null),
            Warning("DV_CODED_TEXT.defining_code.preferred_term", null),
            Warning("DV_CODED_TEXT.value", null));
    }

    [Fact]
    public void GivenCodedTextWithOnlyOwnText_WhenToFhirCode_ThenOnlyTheTextIsReported()
    {
        var source = new DvCodedText { Value = "final", DefiningCode = new CodePhrase { CodeString = "at0038" } };

        var result = _converter.ToFhir(source, "code", ConversionOptions.Default);

        result.ShouldBeLossy("code", "\"at0038\"");
        result.ShouldHaveIssues(Warning("DV_CODED_TEXT.value", null));
    }

    [Fact]
    public void GivenCodedTextWithMappingsAndTextAttributes_WhenToFhirCode_ThenEachIsReported()
    {
        var source = new DvCodedText
        {
            DefiningCode = new CodePhrase { CodeString = "at0038" },
            Mappings = [new TermMapping { Match = '=', Target = Phrase("http://loinc.org", "LA1-1") }],
            Hyperlink = new DvUri { Value = "http://example.org" },
            Formatting = "plain",
            Language = Phrase("ISO_639-1", "en"),
            Encoding = Phrase("IANA_character-sets", "UTF-8"),
        };

        var result = _converter.ToFhir(source, "code", ConversionOptions.Default);

        result.ShouldBeLossy("code", "\"at0038\"");
        result.ShouldHaveIssues(
            Warning("DV_CODED_TEXT.mappings", null),
            Warning("DV_CODED_TEXT.hyperlink", null),
            Warning("DV_CODED_TEXT.formatting", null),
            Warning("DV_CODED_TEXT.language", null),
            Warning("DV_CODED_TEXT.encoding", null));
    }

    [Theory]
    [InlineData(TerminologyIdVersionFormat.None)]
    [InlineData(TerminologyIdVersionFormat.Pipe)]
    [InlineData(TerminologyIdVersionFormat.Parenthetical)]
    [InlineData(TerminologyIdVersionFormat.Hash)]
    public void GivenVersionedTerminologyId_WhenToFhirCode_ThenWholeIdIsDroppedWhateverTheVersionFormat(TerminologyIdVersionFormat format)
    {
        var options = ConversionOptions.Default with { TerminologyIdVersionFormat = format };

        var result = _converter.ToFhir(Phrase("http://loinc.org|2.77", "718-7"), "code", options);

        result.ShouldBeLossy("code", "\"718-7\"");
        result.ShouldHaveIssues(Warning("CODE_PHRASE.terminology_id", null));
    }

    // ── to FHIR: the code must be a FHIR code ────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData(" final")]
    [InlineData("final ")]
    [InlineData("a  b")]
    [InlineData("a\tb")]
    [InlineData("a\nb")]
    [InlineData("a\r\nb")]
    [InlineData("a\u00A0b")]
    [InlineData("a\u2003b")]
    [InlineData("\u0085")]
    [InlineData("\t")]
    public void GivenCodeStringThatIsNotAFhirCode_WhenToFhirCode_ThenUnmappedWithoutDropIssues(string code)
    {
        var phrase = _converter.ToFhir(Phrase(LocalTerminology, code, "final"), "code", ConversionOptions.Default);
        var coded = _converter.ToFhir(new DvCodedText { Value = "final", DefiningCode = Phrase(LocalTerminology, code, "final") }, "code", ConversionOptions.Default);

        phrase.ShouldBeUnmapped();
        phrase.ShouldHaveIssues(Fatal("CODE_PHRASE.code_string[whitespace]", null));
        coded.ShouldBeUnmapped();
        coded.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code.code_string[whitespace]", null));
    }

    [Fact]
    public void GivenCodePhraseWithoutCodeString_WhenToFhirCode_ThenUnmapped()
    {
        var result = _converter.ToFhir(new CodePhrase { TerminologyId = new TerminologyId { Value = LocalTerminology } }, "code", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("CODE_PHRASE.code_string", null));
    }

    [Fact]
    public void GivenCodedTextWithoutDefiningCode_WhenToFhirCode_ThenUnmapped()
    {
        var result = _converter.ToFhir(new DvCodedText { Value = "final" }, "code", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code", null));
    }

    [Fact]
    public void GivenCodedTextDefiningCodeWithoutCodeString_WhenToFhirCode_ThenUnmapped()
    {
        var source = new DvCodedText { Value = "final", DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = LocalTerminology } } };

        var result = _converter.ToFhir(source, "code", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_CODED_TEXT.defining_code.code_string", null));
    }

    [Fact]
    public void GivenPlainDvText_WhenToFhirCode_ThenNoMappingIsReported()
    {
        var result = _converter.ToFhir(new DvText { Value = "final" }, "code", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldHaveSingleItem().Severity.ShouldBe(ConversionIssueSeverity.Fatal);
    }

    // ── to openEHR: the caller supplies the terminology ──────────────────────

    [Fact]
    public void GivenRiStyleFinalStatusAndTerminologyAndText_WhenToOpenEhrCodedText_ThenLosslessCodedText()
    {
        var options = StatusOptions with { PrimitiveCodeText = "Final" };

        var result = _converter.ToOpenEhr(FhirOf("code", "\"final\""), "DV_CODED_TEXT", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("Final");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), LocalTerminology, "final");
        dv.Mappings.ShouldBeNull();
    }

    [Fact]
    public void GivenFinalStatusAndTerminologyOnly_WhenToOpenEhrCodedText_ThenCodeIsTheValueAndTheRawCodeRubricIsReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("code", "\"final\""), "DV_CODED_TEXT", StatusOptions);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("code.text[absent]", RubricRow));
        var dv = result.Value.ShouldBeOfType<DvCodedText>();
        dv.Value.ShouldBe("final");
        ShouldBePhrase(dv.DefiningCode.ShouldNotBeNull(), LocalTerminology, "final");
    }

    [Fact]
    public void GivenEmptyPrimitiveCodeText_WhenToOpenEhrCodedText_ThenItIsAbsentAndTheRawCodeRubricIsReported()
    {
        var options = StatusOptions with { PrimitiveCodeText = string.Empty };

        var result = _converter.ToOpenEhr(FhirOf("code", "\"final\""), "DV_CODED_TEXT", options);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("code.text[absent]", RubricRow));
        result.Value.ShouldBeOfType<DvCodedText>().Value.ShouldBe("final");
    }

    [Fact]
    public void GivenFinalStatusAndTerminology_WhenToOpenEhrCodePhrase_ThenLosslessAndPrimitiveCodeTextIsNotUsed()
    {
        var options = StatusOptions with { PrimitiveCodeText = "Final" };

        var result = _converter.ToOpenEhr(FhirOf("code", "\"final\""), "CODE_PHRASE", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        var phrase = result.Value.ShouldBeOfType<CodePhrase>();
        ShouldBePhrase(phrase, LocalTerminology, "final");
        phrase.PreferredTerm.ShouldBeNull();
    }

    [Theory]
    [InlineData("DV_CODED_TEXT")]
    [InlineData("CODE_PHRASE")]
    public void GivenNoTemplateTerminology_WhenToOpenEhr_ThenUnmappedAndNothingIsSupplied(string targetRmType)
    {
        var result = _converter.ToOpenEhr(FhirOf("code", "\"final\""), targetRmType, ConversionOptions.Default with { PrimitiveCodeText = "Final" });

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("code[terminology-absent]", null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void GivenBlankTemplateTerminology_WhenToOpenEhr_ThenItIsMissing(string terminology)
    {
        var result = _converter.ToOpenEhr(FhirOf("code", "\"final\""), "CODE_PHRASE", ConversionOptions.Default with { TemplateTerminologyId = terminology });

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("code[terminology-absent]", null));
    }

    [Theory]
    [InlineData(TerminologyIdVersionFormat.None)]
    [InlineData(TerminologyIdVersionFormat.Pipe)]
    [InlineData(TerminologyIdVersionFormat.Parenthetical)]
    [InlineData(TerminologyIdVersionFormat.Hash)]
    public void GivenVersionedTemplateTerminology_WhenToOpenEhr_ThenItIsUsedExactlyWhateverTheVersionFormat(TerminologyIdVersionFormat format)
    {
        const string terminology = "http://example.org/status|1.2 (rc#3)";
        var options = ConversionOptions.Default with { TemplateTerminologyId = terminology, TerminologyIdVersionFormat = format };

        var result = _converter.ToOpenEhr(FhirOf("code", "\"final\""), "CODE_PHRASE", options);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), terminology, "final");
    }

    [Theory]
    [InlineData("""{"a":1}""")]
    [InlineData("""["final"]""")]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("1.5")]
    public void GivenCodeThatIsNotAJsonString_WhenToOpenEhr_ThenUnmappedWithoutThrowing(string json)
    {
        foreach (var target in new[] { "DV_CODED_TEXT", "CODE_PHRASE" })
        {
            var result = _converter.ToOpenEhr(FhirOf("code", json), target, StatusOptions);

            result.ShouldBeUnmapped();
            var issue = result.Issues.ShouldHaveSingleItem();
            (issue.Path, issue.Severity, issue.LedgerRow).ShouldBe(("code", ConversionIssueSeverity.Fatal, null));
            issue.Message.ShouldContain("JSON string");
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(" final")]
    [InlineData("final ")]
    [InlineData("a  b")]
    [InlineData("a\tb")]
    [InlineData("a\nb")]
    [InlineData("a\u00A0b")]
    [InlineData("a\u2003b")]
    public void GivenCodeThatIsNotAFhirCode_WhenToOpenEhr_ThenUnmapped(string code)
    {
        var source = new FhirValue("code", FhirVersion.R4, JsonValue.Create(code), primitiveElement: null);
        foreach (var target in new[] { "DV_CODED_TEXT", "CODE_PHRASE" })
        {
            var result = _converter.ToOpenEhr(source, target, StatusOptions);

            result.ShouldBeUnmapped();
            result.ShouldHaveIssues(Fatal("code[whitespace]", null));
        }
    }

    [Fact]
    public void GivenCodeWithSingleInnerSpaces_WhenToOpenEhrCodePhrase_ThenKeptVerbatim()
    {
        var result = _converter.ToOpenEhr(FhirOf("code", "\"not yet final\""), "CODE_PHRASE", StatusOptions);

        ShouldBePhrase(result.Value.ShouldBeOfType<CodePhrase>(), LocalTerminology, "not yet final");
    }

    [Fact]
    public void GivenPrimitiveCompanionAttributes_WhenToOpenEhr_ThenEachIsAWarning()
    {
        var element = new JsonObject { ["id"] = "s1", ["extension"] = new JsonArray(new JsonObject { ["url"] = "http://example.org/x", ["valueString"] = "y" }) };
        var source = new FhirValue("code", FhirVersion.R4, JsonValue.Create("final"), element);
        var options = StatusOptions with { PrimitiveCodeText = "Final" };

        var coded = _converter.ToOpenEhr(source, "DV_CODED_TEXT", options);
        var phrase = _converter.ToOpenEhr(source, "CODE_PHRASE", options);

        coded.Fidelity.ShouldBe(Fidelity.Lossy);
        coded.ShouldHaveIssues(Warning("code.id", null), Warning("code.extension", null));
        coded.Value.ShouldBeOfType<DvCodedText>().Value.ShouldBe("Final");
        phrase.Fidelity.ShouldBe(Fidelity.Lossy);
        phrase.ShouldHaveIssues(Warning("code.id", null), Warning("code.extension", null));
        phrase.Issues.Select(issue => issue.Message).ShouldBe([
            "FHIR code.id has no CODE_PHRASE counterpart and was not carried.",
            "FHIR code.extension has no CODE_PHRASE counterpart and was not carried.",
        ]);
        ShouldBePhrase(phrase.Value.ShouldBeOfType<CodePhrase>(), LocalTerminology, "final");
    }

    [Fact]
    public void GivenSeveralProblems_WhenToOpenEhrCodedText_ThenAllAreReportedTogether()
    {
        var element = new JsonObject { ["id"] = "s1" };
        var source = new FhirValue("code", FhirVersion.R4, JsonValue.Create(" final"), element);

        var result = _converter.ToOpenEhr(source, "DV_CODED_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("code[whitespace]", null), Fatal("code[terminology-absent]", null), Warning("code.id", null));
    }

    // ── options ──────────────────────────────────────────────────────────────

    [Fact]
    public void GivenDefaultOptions_WhenReadingPrimitiveCodeText_ThenItIsAbsent()
    {
        ConversionOptions.Default.PrimitiveCodeText.ShouldBeNull();
    }

    // ── a status round trip ──────────────────────────────────────────────────

    [Fact]
    public void GivenFinalStatus_WhenToOpenEhrAndBack_ThenTheCodeSurvivesAndTheTerminologyDropIsReported()
    {
        var options = StatusOptions with { PrimitiveCodeText = "Final" };
        var dv = _converter.ToOpenEhr(FhirOf("code", "\"final\""), "DV_CODED_TEXT", options).Value.ShouldNotBeNull();

        var back = _converter.ToFhir(dv, "code", options);

        back.ShouldBeLossy("code", "\"final\"");
        back.ShouldHaveIssues(Warning("DV_CODED_TEXT.defining_code.terminology_id", null), Warning("DV_CODED_TEXT.value", null));
    }

    private static CodePhrase Phrase(string terminologyId, string code, string? preferredTerm = null) =>
        new() { TerminologyId = new TerminologyId { Value = terminologyId }, CodeString = code, PreferredTerm = preferredTerm };

    private static void ShouldBePhrase(CodePhrase phrase, string terminologyId, string code)
    {
        phrase.TerminologyId.ShouldNotBeNull().Value.ShouldBe(terminologyId);
        phrase.CodeString.ShouldBe(code);
    }
}
