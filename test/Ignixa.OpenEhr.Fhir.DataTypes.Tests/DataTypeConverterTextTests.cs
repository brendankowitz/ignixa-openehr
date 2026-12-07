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
/// DV_TEXT against FHIR <c>string</c> and <c>markdown</c> (IG mapping <c>dv-text-to-string</c>), including the
/// rendering-markdown, rendering-xhtml and language extensions on the primitive's <c>_name</c> element.
/// </summary>
public class DataTypeConverterTextTests
{
    private const string MarkdownExtension = "http://hl7.org/fhir/StructureDefinition/rendering-markdown";
    private const string XhtmlExtension = "http://hl7.org/fhir/StructureDefinition/rendering-xhtml";
    private const string LanguageExtension = "http://hl7.org/fhir/StructureDefinition/language";

    private const string Row = "dv-text-to-string#";
    private const string LanguageRow = Row + "dv-text.language";
    private const string FormattingRow = Row + "dv-text.formatting";

    private readonly DataTypeConverter _converter = new();

    // ── to FHIR ──────────────────────────────────────────────────────────────

    [Fact]
    public void GivenPlainNoteFixture01_WhenToFhirString_ThenLosslessStringWithoutElement()
    {
        var result = _converter.ToFhir(new DvText { Value = "Patient reports intermittent headache." }, "string", ConversionOptions.Default);

        var value = result.ShouldBeLossless("string", "\"Patient reports intermittent headache.\"");
        value.PrimitiveElement.ShouldBeNull();
    }

    [Fact]
    public void GivenMarkdownWithLanguageFixture02_WhenToFhirString_ThenRenderingAndLanguageExtensions()
    {
        var source = new DvText { Value = "**Allergy:** penicillin", Formatting = "markdown", Language = Phrase("ISO_639-1", "en") };

        var result = _converter.ToFhir(source, "string", ConversionOptions.Default);

        var value = result.ShouldBeLossy("string", "\"**Allergy:** penicillin\"");
        result.ShouldHaveIssues(Warning("DV_TEXT.language.terminology_id", LanguageRow));
        value.PrimitiveElement.ShouldBeJson(
            $$"""{"extension":[{"url":"{{MarkdownExtension}}","valueMarkdown":"**Allergy:** penicillin"},{"url":"{{LanguageExtension}}","valueCode":"en"}]}""");
    }

    [Fact]
    public void GivenEncodedAndLinkedFixture03_WhenToFhirString_ThenEachDropIsReported()
    {
        var source = new DvText
        {
            Value = "Single line only",
            Formatting = "plain_no_newlines",
            Encoding = Phrase("IANA_character-sets", "UTF-8"),
            Hyperlink = new DvUri { Value = "https://example.org/guideline" },
            Mappings = [new TermMapping { Match = '=', Target = Phrase("http://snomed.info/sct", "25064002") }],
        };

        var result = _converter.ToFhir(source, "string", ConversionOptions.Default);

        var value = result.ShouldBeLossy("string", "\"Single line only\"");
        value.PrimitiveElement.ShouldBeNull();
        result.ShouldHaveIssues(
            Warning("DV_TEXT.formatting", FormattingRow),
            Warning("DV_TEXT.encoding", Row + "dv-text.encoding"),
            Warning("DV_TEXT.hyperlink", Row + "dv-text.hyperlink"),
            Warning("DV_TEXT.mappings", Row + "dv-text.mappings"));
    }

    [Fact]
    public void GivenMarkdownFormatting_WhenToFhirMarkdown_ThenLosslessWithoutRenderingExtension()
    {
        var result = _converter.ToFhir(new DvText { Value = "**bold**", Formatting = "markdown" }, "markdown", ConversionOptions.Default);

        var value = result.ShouldBeLossless("markdown", "\"**bold**\"");
        value.PrimitiveElement.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("plain")]
    public void GivenNonMarkdownFormatting_WhenToFhirMarkdown_ThenFormattingIsReported(string? formatting)
    {
        var result = _converter.ToFhir(new DvText { Value = "1 * 2 * 3", Formatting = formatting }, "markdown", ConversionOptions.Default);

        result.ShouldBeLossy("markdown", "\"1 * 2 * 3\"");
        result.ShouldHaveIssues(Warning("DV_TEXT.formatting", FormattingRow));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GivenNoTextValue_WhenToFhirString_ThenUnmappedWithoutThrowing(string? text)
    {
        var result = _converter.ToFhir(new DvText { Value = text }, "string", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_TEXT.value", Row + "dv-text.value"));
    }

    [Fact]
    public void GivenLanguageWithoutCode_WhenToFhirString_ThenLanguageIsReportedAndNotCarried()
    {
        var source = new DvText { Value = "x", Language = new CodePhrase { TerminologyId = new TerminologyId { Value = "ISO_639-1" } } };

        var result = _converter.ToFhir(source, "string", ConversionOptions.Default);

        var value = result.ShouldBeLossy("string", "\"x\"");
        value.PrimitiveElement.ShouldBeNull();
        result.ShouldHaveIssues(Warning("DV_TEXT.language", LanguageRow));
    }

    [Fact]
    public void GivenR5Options_WhenToFhirString_ThenValueIsStampedR5()
    {
        var result = _converter.ToFhir(new DvText { Value = "x" }, "string", ConversionOptions.Default with { FhirVersion = FhirVersion.R5 });

        result.Value.ShouldNotBeNull().FhirVersion.ShouldBe(FhirVersion.R5);
    }

    // ── to openEHR ───────────────────────────────────────────────────────────

    [Fact]
    public void GivenPlainNoteFixture01_WhenToOpenEhrDvText_ThenLossless()
    {
        var result = _converter.ToOpenEhr(FhirOf("string", "\"Patient reports intermittent headache.\""), "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        var dv = result.Value.ShouldBeOfType<DvText>();
        dv.Value.ShouldBe("Patient reports intermittent headache.");
        dv.Formatting.ShouldBeNull();
        dv.Language.ShouldBeNull();
    }

    [Fact]
    public void GivenMarkdownWithLanguageFixture02_WhenToOpenEhrDvText_ThenMarkdownFormattingAndLanguage()
    {
        var source = Text(
            "string",
            "**Allergy:** penicillin",
            $$"""[{"url":"{{MarkdownExtension}}","valueMarkdown":"**Allergy:** penicillin"},{"url":"{{LanguageExtension}}","valueCode":"en"}]""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Issues.ShouldBeEmpty();
        var dv = result.Value.ShouldBeOfType<DvText>();
        dv.Value.ShouldBe("**Allergy:** penicillin");
        dv.Formatting.ShouldBe("markdown");
        ShouldBeLanguage(dv.Language, "en");
    }

    [Fact]
    public void GivenRegionSubtagFixture04_WhenToOpenEhrDvText_ThenAlpha2IsKeptAndSubtagReported()
    {
        var source = Text("string", "Blood pressure recorded at triage", $$"""[{"url":"{{LanguageExtension}}","valueCode":"en-GB"}]""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("string.extension[language][region-subtag]", LanguageRow));
        ShouldBeLanguage(result.Value.ShouldBeOfType<DvText>().Language, "en");
    }

    [Theory]
    [InlineData("gla")]
    [InlineData("EN")]
    [InlineData("x-klingon")]
    public void GivenLanguageOutsideCodeSetFixture05_WhenToOpenEhrDvText_ThenNoLanguageAndReported(string tag)
    {
        var source = Text("string", "Note dictated in Scottish Gaelic", $$"""[{"url":"{{LanguageExtension}}","valueCode":"{{tag}}"}]""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("string.extension[language][outside-code-set]", LanguageRow));
        var dv = result.Value.ShouldBeOfType<DvText>();
        dv.Value.ShouldBe("Note dictated in Scottish Gaelic");
        dv.Language.ShouldBeNull();
    }

    [Fact]
    public void GivenRenderingXhtmlFixture06_WhenToOpenEhrDvText_ThenRenderingIsReportedAndPlainValueKept()
    {
        var source = Text("string", "Allergy: penicillin", $$"""[{"url":"{{XhtmlExtension}}","valueString":"<p><b>Allergy:</b> penicillin</p>"}]""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("string.extension[rendering-xhtml]", Row + "dv-text.formatting.xhtml"));
        var dv = result.Value.ShouldBeOfType<DvText>();
        dv.Value.ShouldBe("Allergy: penicillin");
        dv.Formatting.ShouldBeNull();
    }

    [Fact]
    public void GivenRenderingMarkdownDifferingFromString_WhenToOpenEhrDvText_ThenMarkdownIsKeptAndPlainValueReported()
    {
        var source = Text("string", "Allergy: penicillin", $$"""[{"url":"{{MarkdownExtension}}","valueMarkdown":"**Allergy:** penicillin"}]""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("string.extension[rendering-markdown]", Row + "dv-text.value"));
        var dv = result.Value.ShouldBeOfType<DvText>();
        dv.Value.ShouldBe("**Allergy:** penicillin");
        dv.Formatting.ShouldBe("markdown");
    }

    [Fact]
    public void GivenFhirMarkdown_WhenToOpenEhrDvText_ThenMarkdownFormatting()
    {
        var result = _converter.ToOpenEhr(FhirOf("markdown", "\"**bold**\""), "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        result.Value.ShouldBeOfType<DvText>().Formatting.ShouldBe("markdown");
    }

    [Fact]
    public void GivenUnknownExtensionAndElementId_WhenToOpenEhrDvText_ThenEachIsReported()
    {
        var source = new FhirValue(
            "string",
            FhirVersion.R4,
            JsonValue.Create("x"),
            JsonNode.Parse("""{"id":"e1","extension":[{"url":"http://example.org/other","valueString":"y"}]}""")!.AsObject());

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Issues.Count.ShouldBe(2);
        result.Issues.ShouldAllBe(i => i.Severity == ConversionIssueSeverity.Warning);
        result.Value.ShouldBeOfType<DvText>().Value.ShouldBe("x");
    }

    [Fact]
    public void GivenNonStringLanguageCode_WhenToOpenEhrDvText_ThenLanguageIsReportedAndNotCarried()
    {
        var source = Text("string", "x", $$"""[{"url":"{{LanguageExtension}}","valueCode":7}]""");

        var result = _converter.ToOpenEhr(source, "DV_TEXT", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("string.extension[language]", LanguageRow));
        result.Value.ShouldBeOfType<DvText>().Language.ShouldBeNull();
    }

    [Theory]
    [InlineData("42")]
    [InlineData("{\"value\":\"x\"}")]
    [InlineData("true")]
    public void GivenNonStringJson_WhenToOpenEhrDvText_ThenUnmappedWithoutThrowing(string json)
    {
        var result = _converter.ToOpenEhr(FhirOf("string", json), "DV_TEXT", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("string", Row + "dv-text.value"));
    }

    private static FhirValue Text(string fhirType, string text, string extensionsJson) =>
        new(fhirType, FhirVersion.R4, JsonValue.Create(text), JsonNode.Parse($$"""{"extension":{{extensionsJson}}}""")!.AsObject());

    private static CodePhrase Phrase(string terminologyId, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminologyId }, CodeString = code };

    private static void ShouldBeLanguage(CodePhrase? language, string code)
    {
        var phrase = language.ShouldNotBeNull();
        phrase.TerminologyId.ShouldNotBeNull().Value.ShouldBe("ISO_639-1");
        phrase.CodeString.ShouldBe(code);
    }
}
