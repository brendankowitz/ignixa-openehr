// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>Hand-written FLAT and STRUCTURED documents read through the public formats into exact canonical JSON.</summary>
public class CompositionReadTests
{
    private const string Root = "minimal_observation.en.v1";

    private static WebTemplate Observation => Template(OptFixtures.MinimalObservation);

    /// <summary>A complete observation composition: every value explicit except the derived identity and the entry subject.</summary>
    public const string ObservationFlat = $$"""
        {
          "{{Root}}/language|code": "en",
          "{{Root}}/language|terminology": "ISO_639-1",
          "{{Root}}/territory|code": "UY",
          "{{Root}}/territory|terminology": "ISO_3166-1",
          "{{Root}}/category|code": "433",
          "{{Root}}/category|value": "event",
          "{{Root}}/category|terminology": "openehr",
          "{{Root}}/composer|name": "Dr. House",
          "{{Root}}/context/start_time": "2021-10-16T15:16:16.166-03:00",
          "{{Root}}/context/setting|code": "225",
          "{{Root}}/context/setting|value": "home",
          "{{Root}}/context/setting|terminology": "openehr",
          "{{Root}}/minimal:0/language|code": "en",
          "{{Root}}/minimal:0/language|terminology": "ISO_639-1",
          "{{Root}}/minimal:0/encoding|code": "UTF-8",
          "{{Root}}/minimal:0/encoding|terminology": "IANA_character-sets",
          "{{Root}}/minimal:0/history_origin": "2021-09-22T22:06:22.352-03:00",
          "{{Root}}/minimal:0/time": "2021-09-22T22:06:22.359-03:00",
          "{{Root}}/minimal:0/text": "first value"
        }
        """;

    /// <summary>The canonical JSON <see cref="ObservationFlat"/> reads to (object members sorted).</summary>
    public const string ObservationCanonical = """
        {"_type":"COMPOSITION","archetype_details":{"_type":"ARCHETYPED","archetype_id":{"_type":"ARCHETYPE_ID","value":"openEHR-EHR-COMPOSITION.minimal.v1"},"rm_version":"1.1.0","template_id":{"_type":"TEMPLATE_ID","value":"minimal_observation.en.v1"}},"archetype_node_id":"openEHR-EHR-COMPOSITION.minimal.v1","category":{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"433","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"event"},"composer":{"_type":"PARTY_IDENTIFIED","name":"Dr. House"},"content":[{"_type":"OBSERVATION","archetype_details":{"_type":"ARCHETYPED","archetype_id":{"_type":"ARCHETYPE_ID","value":"openEHR-EHR-OBSERVATION.minimal.v1"},"rm_version":"1.1.0"},"archetype_node_id":"openEHR-EHR-OBSERVATION.minimal.v1","data":{"_type":"HISTORY","archetype_node_id":"at0001","events":[{"_type":"POINT_EVENT","archetype_node_id":"at0002","data":{"_type":"ITEM_TREE","archetype_node_id":"at0003","items":[{"_type":"ELEMENT","archetype_node_id":"at0004","name":{"_type":"DV_TEXT","value":"text"},"value":{"_type":"DV_TEXT","value":"first value"}}],"name":{"_type":"DV_TEXT","value":"Arbol"}},"name":{"_type":"DV_TEXT","value":"Cualquier evento"},"time":{"_type":"DV_DATE_TIME","value":"2021-09-22T22:06:22.359-03:00"}}],"name":{"_type":"DV_TEXT","value":"Event Series"},"origin":{"_type":"DV_DATE_TIME","value":"2021-09-22T22:06:22.352-03:00"}},"encoding":{"_type":"CODE_PHRASE","code_string":"UTF-8","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_character-sets"}},"language":{"_type":"CODE_PHRASE","code_string":"en","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"}},"name":{"_type":"DV_TEXT","value":"Minimal"},"subject":{"_type":"PARTY_SELF"}}],"context":{"_type":"EVENT_CONTEXT","setting":{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"225","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"home"},"start_time":{"_type":"DV_DATE_TIME","value":"2021-10-16T15:16:16.166-03:00"}},"language":{"_type":"CODE_PHRASE","code_string":"en","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"}},"name":{"_type":"DV_TEXT","value":"Minimal"},"territory":{"_type":"CODE_PHRASE","code_string":"UY","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_3166-1"}}}
        """;

    [Fact]
    public void GivenHandWrittenFlat_WhenRead_ThenExactCanonicalJson()
    {
        SdtReadResult result = ReadFlat(Observation, ObservationFlat);

        Canonical(result.Accepted()).ShouldBe(ObservationCanonical.Trim());
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheSameFieldsAsStructured_WhenRead_ThenTheSameCanonicalJson()
    {
        SdtReadResult result = ReadStructured(Observation, $$"""
            {
              "{{Root}}": {
                "language": [{ "|code": "en", "|terminology": "ISO_639-1" }],
                "territory": [{ "|code": "UY", "|terminology": "ISO_3166-1" }],
                "category": [{ "|code": "433", "|value": "event", "|terminology": "openehr" }],
                "composer": [{ "|name": "Dr. House" }],
                "context": [{ "start_time": ["2021-10-16T15:16:16.166-03:00"], "setting": [{ "|code": "225", "|value": "home", "|terminology": "openehr" }] }],
                "minimal": [{
                  "language": [{ "|code": "en", "|terminology": "ISO_639-1" }],
                  "encoding": [{ "|code": "UTF-8", "|terminology": "IANA_character-sets" }],
                  "history_origin": ["2021-09-22T22:06:22.352-03:00"],
                  "time": ["2021-09-22T22:06:22.359-03:00"],
                  "text": ["first value"]
                }]
              }
            }
            """);

        Canonical(result.Accepted()).ShouldBe(ObservationCanonical.Trim());
    }

    [Fact]
    public void GivenContextShorthand_WhenRead_ThenDefaultsFillTheEmptySlotsAndTheClockIsReported()
    {
        SdtReadResult result = ReadFlat(Observation, $$"""
            {
              "ctx/language": "en",
              "ctx/territory": "UY",
              "ctx/composer_name": "Dr. House",
              "{{Root}}/category|code": "433",
              "{{Root}}/category|value": "event",
              "{{Root}}/category|terminology": "openehr",
              "{{Root}}/minimal:0/text": "first value"
            }
            """);

        Canonical(result.Accepted()).ShouldBe(Normalize("""
            {"_type":"COMPOSITION","archetype_details":{"_type":"ARCHETYPED","archetype_id":{"_type":"ARCHETYPE_ID","value":"openEHR-EHR-COMPOSITION.minimal.v1"},"rm_version":"1.1.0","template_id":{"_type":"TEMPLATE_ID","value":"minimal_observation.en.v1"}},"archetype_node_id":"openEHR-EHR-COMPOSITION.minimal.v1",
             "category":{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"433","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"event"},
             "composer":{"_type":"PARTY_IDENTIFIED","name":"Dr. House"},
             "content":[{"_type":"OBSERVATION","archetype_details":{"_type":"ARCHETYPED","archetype_id":{"_type":"ARCHETYPE_ID","value":"openEHR-EHR-OBSERVATION.minimal.v1"},"rm_version":"1.1.0"},"archetype_node_id":"openEHR-EHR-OBSERVATION.minimal.v1",
               "data":{"_type":"HISTORY","archetype_node_id":"at0001","events":[{"_type":"POINT_EVENT","archetype_node_id":"at0002",
                 "data":{"_type":"ITEM_TREE","archetype_node_id":"at0003","items":[{"_type":"ELEMENT","archetype_node_id":"at0004","name":{"_type":"DV_TEXT","value":"text"},"value":{"_type":"DV_TEXT","value":"first value"}}],"name":{"_type":"DV_TEXT","value":"Arbol"}},
                 "name":{"_type":"DV_TEXT","value":"Cualquier evento"},"time":{"_type":"DV_DATE_TIME","value":"2026-12-18T03:35:35.3460000Z"}}],
                 "name":{"_type":"DV_TEXT","value":"Event Series"},"origin":{"_type":"DV_DATE_TIME","value":"2026-12-18T03:35:35.3460000Z"}},
               "encoding":{"_type":"CODE_PHRASE","code_string":"UTF-8","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_character-sets"}},
               "language":{"_type":"CODE_PHRASE","code_string":"en","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"}},
               "name":{"_type":"DV_TEXT","value":"Minimal"},"subject":{"_type":"PARTY_SELF"}}],
             "context":{"_type":"EVENT_CONTEXT","setting":{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"238","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"other care"},"start_time":{"_type":"DV_DATE_TIME","value":"2026-12-18T03:35:35.3460000Z"}},
             "language":{"_type":"CODE_PHRASE","code_string":"en","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"}},"name":{"_type":"DV_TEXT","value":"Minimal"},
             "territory":{"_type":"CODE_PHRASE","code_string":"UY","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_3166-1"}}}
            """));
        result.Warnings().ShouldBe(["defaulted-time /context/start_time", "defaulted-time /content[0]/data/origin"]);
    }

    [Fact]
    public void GivenAnUnknownField_WhenRead_ThenTheReadIsRefusedWithNoComposition() =>
        ReadFlat(Observation, ObservationFlat.Replace("/minimal:0/text\"", "/minimal:0/texts\"", StringComparison.Ordinal)).Refused()
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/content[0]", 18, SdtIssueKind.Segment, (36, 5)));

    [Fact]
    public void GivenAnElementNullFlavourByCode_WhenRead_ThenItIsTheOpenEhrFlavourWithItsRubric()
    {
        Rm.Composition composition = ReadFlat(Observation, ObservationFlat.Replace(
            $"\"{Root}/minimal:0/text\": \"first value\"", $"\"{Root}/minimal:0/text/_null_flavour|code\": \"271\"", StringComparison.Ordinal)).Accepted();

        Element(composition).ShouldBe("""{"_type":"ELEMENT","archetype_node_id":"at0004","name":{"_type":"DV_TEXT","value":"text"},"null_flavour":{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"271","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"}},"value":"no information"}}""");
    }

    [Theory]
    [InlineData("999", "openehr")]
    [InlineData("271", "local")]
    public void GivenANullFlavourOutsideTheOpenEhrSet_WhenRead_ThenInvalidValue(string code, string terminology)
    {
        string flavour = $"\"{Root}/minimal:0/text/_null_flavour|code\": \"{code}\", \"{Root}/minimal:0/text/_null_flavour|terminology\": \"{terminology}\", \"{Root}/minimal:0/text/_null_flavour|value\": \"x\"";
        ReadFlat(Observation, ObservationFlat.Replace($"\"{Root}/minimal:0/text\": \"first value\"", flavour, StringComparison.Ordinal)).Refused()
            .ShouldBe(Issue("invalid-value", "Invalid field value.", "/content[0]/data/events[0]/data/items[0]/null_flavour", 20));
    }

    [Fact]
    public void GivenAnExplicitName_WhenRead_ThenItReplacesTheDerivedName()
    {
        Rm.Composition composition = ReadFlat(Observation, With($"\"{Root}/minimal:0/text/_name\": \"Renamed\"")).Accepted();

        Element(composition).ShouldBe("""{"_type":"ELEMENT","archetype_node_id":"at0004","name":{"_type":"DV_TEXT","value":"Renamed"},"value":{"_type":"DV_TEXT","value":"first value"}}""");
    }

    [Fact]
    public void GivenArchetypeDetailsOfAnOlderRmVersion_WhenRead_ThenTheyArePreserved()
    {
        Rm.Composition composition = ReadFlat(Observation, With($$"""
            "{{Root}}/minimal:0/_archetype_details|raw": {"_type":"ARCHETYPED","archetype_id":{"value":"openEHR-EHR-OBSERVATION.minimal.v1"},"template_id":{"value":"minimal_observation.en.v1"},"rm_version":"1.0.2"}
            """)).Accepted();

        Canonical(composition.Content![0].ArchetypeDetails!).ShouldBe("""{"_type":"ARCHETYPED","archetype_id":{"_type":"ARCHETYPE_ID","value":"openEHR-EHR-OBSERVATION.minimal.v1"},"rm_version":"1.0.2","template_id":{"_type":"TEMPLATE_ID","value":"minimal_observation.en.v1"}}""");
    }

    [Theory]
    [InlineData("openEHR-EHR-OBSERVATION.other.v1", "minimal_observation.en.v1")]
    [InlineData("openEHR-EHR-OBSERVATION.minimal.v1", "another_template")]
    public void GivenArchetypeDetailsThatChangeTheIdentity_WhenRead_ThenTemplateMismatch(string archetypeId, string templateId) =>
        ReadFlat(Observation, With($$"""
            "{{Root}}/minimal:0/_archetype_details|raw": {"_type":"ARCHETYPED","archetype_id":{"value":"{{archetypeId}}"},"template_id":{"value":"{{templateId}}"},"rm_version":"1.0.2"}
            """)).Refused()
            .ShouldBe(Issue("template-mismatch", "Template identity mismatch.", "/content[0]/archetype_details", 19));

    [Fact]
    public void GivenAFieldOnAnEventsGeneratedOffsetNode_WhenRead_ThenUnknownKeyAsTheOffsetIsDerived()
    {
        WebTemplate events = Context.ContextTemplates.Events(firstOffset: Context.ContextTemplates.Offset("PT1H"));
        events.Tree.SelfAndDescendants().ShouldContain(node => node.Id == "offset");

        ReadFlat(events, $$"""{ {{InlineBase}}, "sdt_inline.v1/obs/first:0/value": "a", "sdt_inline.v1/obs/first:0/offset": "PT2H" }""").Refused()
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/content/data/events[0]", 5, SdtIssueKind.Segment, (26, 6)));
    }

    [Fact]
    public void GivenAnExplicitCodeFromAListWithoutTerminology_WhenRead_ThenItIsLocalWithAnAssumedTerminologyWarning()
    {
        SdtReadResult result = ReadFlat(
            Context.ContextTemplates.Events(category: "at0000", categoryTerminology: "local"),
            $$"""{ {{InlineBase}}, "sdt_inline.v1/category|code": "at0000", "sdt_inline.v1/obs/first:0/value": "a" }""");

        Canonical(result.Accepted().Category!).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"at0000","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"}},"value":"Inline"}""");
        result.Warnings().ShouldBe(["assumed-terminology /category"]);
    }

    private const string InlineBase = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"2021-01-01T10:00:00Z\"";

    [Fact]
    public void GivenALateRefusal_WhenRead_ThenNoCompositionAndOnlyThatIssue()
    {
        SdtReadResult result = ReadFlat(Observation, ObservationFlat.Replace("\"2021-09-22T22:06:22.359-03:00\"", "\"not a time\"", StringComparison.Ordinal));

        result.Composition.ShouldBeNull();
        result.Refused().Code.ShouldBe("invalid-value");
    }

    [Fact]
    public void GivenOneFormatInstanceUsedConcurrently_WhenRead_ThenEveryReadIsIndependentAndEqual()
    {
        WebTemplate template = Observation;
        string[] results = new string[64];

        Parallel.For(0, results.Length, index => results[index] = Canonical(ReadFlat(template, ObservationFlat).Accepted()));

        results.ShouldAllBe(json => json == ObservationCanonical.Trim());
    }

    /// <summary>Returns <see cref="ObservationFlat"/> with <paramref name="fields"/> (FLAT members) appended.</summary>
    private static string With(string fields) => ObservationFlat.TrimEnd().TrimEnd('}') + ",\n" + fields + "\n}";

    private static string Element(Rm.Composition composition) =>
        Canonical(((Rm.ItemTree)((Rm.Observation)composition.Content![0]).Data!.Events![0].Data!).Items![0]);
}
