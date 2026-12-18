// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>Text, coded text (local, openEHR, external, unconstrained, merged), code phrases and term mappings.</summary>
public class SdtTextValueTests
{
    private const string Unresolved = "unresolved-term";
    private const string UnresolvedMessage = "Term cannot be resolved.";

    private const string MappingFields = """
        "/_mapping:0|match": "=",
        "/_mapping:0/target|code": "123",
        "/_mapping:0/target|terminology": "SNOMED-CT",
        "/_mapping:0/target|preferred_term": "Pref",
        "/_mapping:0/purpose|code": "p1",
        "/_mapping:0/purpose|terminology": "ext",
        "/_mapping:0/purpose|value": "Purpose"
        """;

    private const string MappingJson =
        "\"mappings\":" + """[{"_type":"TERM_MAPPING","match":"=","purpose":{"_type":"DV_CODED_TEXT","value":"Purpose","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ext"},"code_string":"p1"}},"target":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"SNOMED-CT"},"code_string":"123","preferred_term":"Pref"}}]""";

    [Fact]
    public void GivenBareText_WhenRead_ThenItIsKeptUntrimmed() =>
        Read("text", """{ "": "  two  spaces " }""").Json().ShouldBe("""{"_type":"DV_TEXT","value":"  two  spaces "}""");

    [Fact]
    public void GivenValueSuffixOnText_WhenRead_ThenItIsTheBareValue() =>
        Read("text", """{ "|value": "a" }""").Json().ShouldBe("""{"_type":"DV_TEXT","value":"a"}""");

    [Fact]
    public void GivenEmptyText_WhenRead_ThenEmptyIsNotAbsent() =>
        Read("text", """{ "": "" }""").Json().ShouldBe("""{"_type":"DV_TEXT","value":""}""");

    [Fact]
    public void GivenTextMetadata_WhenRead_ThenFormattingLanguageEncodingAndMappingsAreSet() =>
        Read("text", $$"""
            {
              "": "a",
              "|formatting": "plain",
              "/_language|code": "en",
              "/_language|terminology": "ISO_639-1",
              "/_encoding|code": "UTF-8",
              "/_encoding|terminology": "IANA_character-sets",
              {{MappingFields}}
            }
            """).Json().ShouldBe(
            """{"_type":"DV_TEXT","value":"a","formatting":"plain",""" + MappingJson
            + ""","language":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"},"code_string":"en"},"encoding":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_character-sets"},"code_string":"UTF-8"}}""");

    [Fact]
    public void GivenMappingIndicesWithAHole_WhenRead_ThenCardinalityAtTheHighestIndex() =>
        Read("text", """{ "": "a", "/_mapping:1|match": "=" }""").Refused()
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", 1, "/value/mappings[1]", SdtIssueKind.Index, (32, 1)));

    [Fact]
    public void GivenMappingWithoutMatch_WhenRead_ThenMissingRequiredAtTheMapping() =>
        Read("text", """{ "": "a", "/_mapping:0/target|code": "1", "/_mapping:0/target|terminology": "t" }""").Refused()
            .ShouldBe(Issue("missing-required", "Required field missing.", 2, "/value/mappings[0]"));

    [Fact]
    public void GivenMappingWithoutTarget_WhenRead_ThenMissingRequiredAtTheMapping() =>
        Read("text", """{ "": "a", "/_mapping:0|match": "=" }""").Refused()
            .ShouldBe(Issue("missing-required", "Required field missing.", 1, "/value/mappings[0]"));

    [Fact]
    public void GivenMappingWithoutTarget_WhenRoundTripped_ThenOnlyTheMappingIsAFragment() =>
        RoundTrip("text", new DvText { Value = "a", Mappings = [new TermMapping { Match = '=' }] })
            .ShouldBe([" \"a\"", """/_mapping:0|raw {"_type":"TERM_MAPPING","match":"="}"""]);

    [Theory]
    [InlineData("text")]
    [InlineData("merged")]
    public void GivenTextWithoutItsValue_WhenRead_ThenMissingRequired(string element) =>
        Read(element, """{ "|formatting": "plain" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 0));

    [Fact]
    public void GivenTextWithoutItsValue_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var text = new DvText { Formatting = "plain" };
        Write("text", text).RequiresFragment.ShouldBeTrue();
        RoundTrip("text", text).ShouldBe(["|raw"]);
    }

    [Theory]
    [InlineData("\"==\"")]
    [InlineData("\"\"")]
    [InlineData("\"\\ud83d\\ude00\"")]
    [InlineData("1")]
    public void GivenMatchThatIsNotOneCharacter_WhenRead_ThenInvalidValue(string match) =>
        Read("text", $$"""{ "": "a", "/_mapping:0|match": {{match}} }""").Refused()
            .ShouldBe(Issue("invalid-value", "Invalid field value.", 1, "/value/mappings[0]"));

    [Fact]
    public void GivenLocalCodeOnly_WhenRead_ThenTerminologyAndDisplayComeFromTheTemplate() =>
        Read("coded", """{ "|code": "at0101" }""").Json()
            .ShouldBe("""{"_type":"DV_CODED_TEXT","value":"First","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0101"}}""");

    [Fact]
    public void GivenLocalCodeWithItsOwnDisplay_WhenRead_ThenTheExplicitDisplayWins() =>
        Read("coded", """{ "|code": "at0101", "|value": "Erste" }""").Json()
            .ShouldBe("""{"_type":"DV_CODED_TEXT","value":"Erste","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0101"}}""");

    [Fact]
    public void GivenLocalCodeInTheDefaultLanguage_WhenReadInEnglish_ThenTheEnglishLabelIsUsed() =>
        Read("coded", """{ "|code": "at0102" }""", language: "en").Json()
            .ShouldBe("""{"_type":"DV_CODED_TEXT","value":"Second","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0102"}}""");

    [Fact]
    public void GivenLocalCodeWithoutDisplay_WhenReadInALanguageWithoutLabels_ThenUnresolvedTerm() =>
        Read("coded", """{ "|code": "at0101" }""", language: "de").Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, 0));

    [Fact]
    public void GivenUnlistedLocalCodeWithoutTerminology_WhenRead_ThenUnresolvedTerm() =>
        Read("coded", """{ "|code": "at0199", "|value": "x" }""").Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, 1));

    [Fact]
    public void GivenAnotherTerminologyForAListedCode_WhenTheDisplayIsOmitted_ThenUnresolvedTerm() =>
        Read("coded", """{ "|code": "at0101", "|terminology": "SNOMED-CT" }""").Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, 1));

    [Fact]
    public void GivenOpenEhrCodeWithARubric_WhenRead_ThenTerminologyAndDisplayAreDerived() =>
        Read("openehr_coded", """{ "|code": "433" }""").Json()
            .ShouldBe("""{"_type":"DV_CODED_TEXT","value":"event","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"433"}}""");

    [Fact]
    public void GivenOpenEhrCodeWithoutARubric_WhenTheDisplayIsOmitted_ThenUnresolvedTerm() =>
        Read("openehr_coded", """{ "|code": "434" }""").Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, 0));

    [Fact]
    public void GivenOpenEhrCodeWithoutARubric_WhenTheDisplayIsGiven_ThenOnlyTheTerminologyIsDerived() =>
        Read("openehr_coded", """{ "|code": "434", "|value": "persistent" }""").Json()
            .ShouldBe("""{"_type":"DV_CODED_TEXT","value":"persistent","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"434"}}""");

    [Theory]
    [InlineData("""{ "|code": "123" }""", 0)]
    [InlineData("""{ "|code": "123", "|value": "Heart" }""", 1)]
    [InlineData("""{ "|code": "123", "|terminology": "SNOMED-CT" }""", 1)]
    public void GivenExternalCodeWithoutBothTerminologyAndDisplay_WhenRead_ThenUnresolvedTerm(string fields, int ordinal) =>
        Read("external_coded", fields).Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, ordinal));

    [Fact]
    public void GivenExternalCodeWithTerminologyDisplayAndPreferredTerm_WhenRead_ThenAllAreKept() =>
        Read("external_coded", """{ "|code": "123", "|terminology": "SNOMED-CT", "|value": "Heart", "|preferred_term": "Cardiac" }""").Json()
            .ShouldBe("""{"_type":"DV_CODED_TEXT","value":"Heart","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"SNOMED-CT"},"code_string":"123","preferred_term":"Cardiac"}}""");

    [Fact]
    public void GivenUnconstrainedCodeOnly_WhenRead_ThenUnresolvedTerm() =>
        Read("free_coded", """{ "|code": "x" }""").Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, 0));

    [Fact]
    public void GivenCodedDisplayWithoutCode_WhenRead_ThenMissingRequired() =>
        Read("free_coded", """{ "|value": "x", "|terminology": "t" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenBareValueOnCodedText_WhenRead_ThenUnknownField() =>
        Read("coded", """{ "": "at0101" }""").Refused().ShouldBe(Issue("unknown-key", "Unknown field.", 0));

    [Fact]
    public void GivenOtherOnMergedLeaf_WhenRead_ThenFreeText() =>
        Read("merged", """{ "|other": "free" }""").Json().ShouldBe("""{"_type":"DV_TEXT","value":"free"}""");

    [Fact]
    public void GivenOtherWithTextMetadataOnMergedLeaf_WhenRead_ThenTheMetadataApplies() =>
        Read("merged", """{ "|other": "free", "|formatting": "plain" }""").Json().ShouldBe("""{"_type":"DV_TEXT","value":"free","formatting":"plain"}""");

    [Fact]
    public void GivenCodeOnMergedLeaf_WhenRead_ThenCodedText() =>
        Read("merged", """{ "|code": "at0102" }""").Json()
            .ShouldBe("""{"_type":"DV_CODED_TEXT","value":"Second","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0102"}}""");

    [Fact]
    public void GivenOtherOnAPlainTextNode_WhenRead_ThenUnknownSuffix() =>
        Read("text", """{ "|other": "x" }""").Refused().ShouldBe(Issue("unknown-suffix", "Unknown attribute suffix.", 0, "/content/items", SdtIssueKind.Suffix, (23, 5)));

    [Fact]
    public void GivenPlainAndMetadataText_WhenRoundTripped_ThenTheBareFormAndSubPathsAreEmitted()
    {
        RoundTrip("text", new DvText { Value = "a" }).ShouldBe([" \"a\""]);
        RoundTrip("text", new DvText
        {
            Value = "a",
            Formatting = string.Empty,
            Language = Phrase("ISO_639-1", "en"),
            Mappings = [new TermMapping { Match = '>', Target = Phrase("SNOMED-CT", "1", "P"), Purpose = Coded("ext", "p", "Purpose") }],
        }).ShouldBe(
        [
            " \"a\"",
            "|formatting \"\"",
            "/_language|code \"en\"",
            "/_language|terminology \"ISO_639-1\"",
            "/_mapping:0|match \">\"",
            "/_mapping:0/target|code \"1\"",
            "/_mapping:0/target|terminology \"SNOMED-CT\"",
            "/_mapping:0/target|preferred_term \"P\"",
            "/_mapping:0/purpose|code \"p\"",
            "/_mapping:0/purpose|value \"Purpose\"",
            "/_mapping:0/purpose|terminology \"ext\"",
        ]);
    }

    [Fact]
    public void GivenTextWithHyperlink_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var text = new DvText { Value = "a", Hyperlink = new DvUri { Value = "http://x" } };
        Write("text", text).RequiresFragment.ShouldBeTrue();
        RoundTrip("text", text).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenDerivableLocalCode_WhenRoundTripped_ThenTheFullTripleIsStillEmitted() =>
        RoundTrip("coded", Coded("local", "at0101", "First")).ShouldBe(["|code \"at0101\"", "|value \"First\"", "|terminology \"local\""]);

    [Fact]
    public void GivenCodedTextWithPreferredTermAndMetadata_WhenRoundTripped_ThenEverythingIsEmitted()
    {
        DvCodedText coded = Coded("SNOMED-CT", "123", "Heart");
        coded.DefiningCode!.PreferredTerm = "Cardiac";
        coded.Formatting = "f";
        RoundTrip("external_coded", coded).ShouldBe(
            ["|code \"123\"", "|value \"Heart\"", "|terminology \"SNOMED-CT\"", "|preferred_term \"Cardiac\"", "|formatting \"f\""]);
    }

    [Fact]
    public void GivenCodedTextWithoutDisplay_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var coded = new DvCodedText { DefiningCode = Phrase("local", "at0101") };
        Write("coded", coded).RequiresFragment.ShouldBeTrue();
        RoundTrip("coded", coded).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenFreeTextAtTheMergedLeaf_WhenRoundTripped_ThenOtherIsEmitted() =>
        RoundTrip("merged", new DvText { Value = "free", Formatting = "plain" }).ShouldBe(["|other \"free\"", "|formatting \"plain\""]);

    [Fact]
    public void GivenFreeTextWithoutValueAtTheMergedLeaf_WhenRoundTripped_ThenATextFragmentIsReadByItsOwnType() =>
        RoundTrip("merged", new DvText { Formatting = "plain" }).ShouldBe(["|raw"]);

    [Fact]
    public void GivenCodedTextInAPlainTextNode_WhenRoundTripped_ThenAFragmentKeepsTheSubtype() =>
        RoundTrip("text", Coded("local", "at1", "x")).ShouldBe(["|raw"]);

    [Fact]
    public void GivenMappingWhoseTargetHasAnotherTerminologyIdType_WhenRoundTripped_ThenOnlyTheTargetIsAFragment()
    {
        var text = new DvText { Value = "a", Mappings = [new TermMapping { Match = '=', Target = new CodePhrase { CodeString = "1" } }] };
        RoundTrip("text", text).ShouldBe([" \"a\"", "/_mapping:0|match \"=\"", """/_mapping:0/target|raw {"_type":"CODE_PHRASE","code_string":"1"}"""]);
    }

    internal static CodePhrase Phrase(string terminology, string code, string? preferred = null) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code, PreferredTerm = preferred };

    internal static DvCodedText Coded(string terminology, string code, string display) => new() { Value = display, DefiningCode = Phrase(terminology, code) };
}
