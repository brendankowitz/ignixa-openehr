// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Examples;
using Ignixa.OpenEhr.Sdt.Tests.Objects;
using Ignixa.OpenEhr.Sdt.Tests.Parsing;
using Ignixa.OpenEhr.Sdt.Tests.Values;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// Simplified-format identifiers share the OPT parser's ceiling of 256 UTF-16 code units (M1-23 design §1): each key
/// segment (root, path segment, RM attribute without its <c>_</c> marker, context field) and suffix, without its index,
/// is refused past it with <c>key-length-limit</c>; each identifier value (a code, a terminology, <c>ctx/language</c>,
/// <c>ctx/territory</c>, a fragment's <c>_type</c> and the codes, terminologies, archetype ids and node ids a fragment or
/// a written composition holds at any depth) with <c>value-limit</c>. Both are <c>Limit</c> refusals with the fixed
/// message <c>Format limit exceeded.</c>, which quotes nothing. Free text stays unbounded by it.
/// </summary>
public class SdtIdentifierLimitTests
{
    private const int Limit = 256;

    private const string LimitMessage = "Format limit exceeded.";

    private const string ObservationRoot = "minimal_observation.en.v1";

    private static WebTemplate ObservationTemplate => CompositionHarness.Template(OptFixtures.MinimalObservation);

    public static TheoryData<string, string, int> KeyForms => new()
    {
        { "root", string.Empty, 0 },
        { "path segment", "a/", 2 },
        { "RM attribute", "a/_", 3 },
        { "indexed segment", "a/", 2 },
        { "context field", "ctx/", 4 },
        { "suffix", "a|", 2 },
        { "indexed suffix", "a|", 2 },
    };

    [Theory]
    [MemberData(nameof(KeyForms))]
    public void GivenAKeyPartAtTheLimit_WhenParsed_ThenItIsAcceptedAndOneCharacterMoreIsKeyLengthLimitPastIt(string form, string head, int start)
    {
        string tail = form.StartsWith("indexed", StringComparison.Ordinal) ? ":7" : string.Empty;

        FlatKeyParser.Parse(head + Id(Limit) + tail).IsSuccess.ShouldBeTrue();

        FlatKeyParserTests.Refused(head + Id(Limit + 1) + tail)
            .ShouldBe(FlatKeyParserTests.Issue("key-length-limit", SdtIssueKind.Limit, start + Limit, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenADocumentWithASegmentOverTheLimit_WhenRead_ThenKeyLengthLimitAtItsField(bool structured)
    {
        string segment = Id(Limit + 1);
        string json = structured
            ? $$"""{ "{{ObservationRoot}}": { "{{segment}}": [ "x" ] } }"""
            : $$"""{ "{{ObservationRoot}}/{{segment}}": "x" }""";

        SdtIssue refusal = (structured ? CompositionHarness.ReadStructured(ObservationTemplate, json) : CompositionHarness.ReadFlat(ObservationTemplate, json)).Refused();

        refusal.Code.ShouldBe("key-length-limit");
        refusal.Kind.ShouldBe(SdtIssueKind.Limit);
        refusal.Message.ShouldBe(LimitMessage);
    }

    public static TheoryData<string, string, int> Values => new()
    {
        { "free_coded", """{ "|code": "@@", "|terminology": "t", "|value": "v" }""", 0 },
        { "free_coded", """{ "|code": "c", "|terminology": "@@", "|value": "v" }""", 1 },
        { "text", """{ "": "a", "/_mapping:0|match": "=", "/_mapping:0/target|code": "@@", "/_mapping:0/target|terminology": "t" }""", 2 },
        { "text", """{ "": "a", "/_language|code": "en", "/_language|terminology": "@@" }""", 2 },
        { "parsable", """{ "": "x", "|formalism": "f", "/_charset|code": "@@", "/_charset|terminology": "IANA_character-sets" }""", 2 },
        { "quantity", """{ "|magnitude": 1, "|unit": "kg", "|normal_status": "@@" }""", 2 },
        { "multimedia", """{ "": "http://x", "|mediatype": "@@", "|size": 1 }""", 1 },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void GivenAnIdentifierValueOverTheLimit_WhenRead_ThenValueLimitAtItsField(string element, string fields, int ordinal)
    {
        ValueHarness.Read(element, fields.Replace("@@", Id(Limit + 1), StringComparison.Ordinal)).Refused()
            .ShouldBe(ValueHarness.Issue("value-limit", LimitMessage, ordinal, "/", SdtIssueKind.Limit));
    }

    [Theory]
    [InlineData("""{ "|code": "@@", "|terminology": "t", "|value": "v" }""")]
    [InlineData("""{ "|code": "c", "|terminology": "@@", "|value": "v" }""")]
    public void GivenIdentifierValuesAtTheLimit_WhenRead_ThenTheyAreKept(string fields)
    {
        string json = ValueHarness.Read("free_coded", fields.Replace("@@", Id(Limit), StringComparison.Ordinal)).Json();

        json.ShouldContain(Id(Limit));
    }

    [Fact]
    public void GivenACodeEscapedAtSixBytesPerUnit_WhenRead_ThenTheLimitCountsDecodedUnitsAndTheLongerTokenIsRefusedBeforeDecoding()
    {
        static string Escaped(int length) => string.Concat(Enumerable.Repeat("\\u0078", length));

        ValueHarness.Read("free_coded", $$"""{ "|code": "{{Escaped(Limit)}}", "|terminology": "t", "|value": "v" }""").Json().ShouldContain(Id(Limit));
        ValueHarness.Read("free_coded", $$"""{ "|code": "{{Escaped(Limit + 1)}}", "|terminology": "t", "|value": "v" }""").Refused()
            .ShouldBe(ValueHarness.Issue("value-limit", LimitMessage, 0, "/", SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenAnOrdinalCodeOverTheLimit_WhenRead_ThenValueLimitRatherThanAnUnresolvedLookup()
    {
        ValueHarness.Read("ordinal", $$"""{ "|code": "{{Id(Limit)}}" }""").Refused().Code.ShouldBe("unresolved-term");
        ValueHarness.Read("ordinal", $$"""{ "|code": "{{Id(Limit + 1)}}" }""").Refused()
            .ShouldBe(ValueHarness.Issue("value-limit", LimitMessage, 0, "/", SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenALinkMeaningCodeOverTheLimit_WhenRead_ThenValueLimit()
    {
        static string Fields(string code) =>
            $$"""{ "|type": "t", "|target": "ehr://p", "|meaning|code": "{{code}}", "|meaning|value": "V", "|meaning|terminology": "local" }""";

        ObjectHarness.Read(ObjectTarget.Link, Fields(Id(Limit))).Json().ShouldContain(Id(Limit));
        ObjectHarness.Read(ObjectTarget.Link, Fields(Id(Limit + 1))).Refused().Code.ShouldBe("value-limit");
    }

    [Fact]
    public void GivenAParticipationModeRowWhoseCodeIsOverTheLimit_WhenTheModeIsResolvedFromIt_ThenValueLimit()
    {
        string fields = """{ "|function": "requester", "|mode": "far away", "|name": "Dr. Marcus Johnson" }""";

        ObjectHarness.Read(ObjectTarget.Participation, fields, ObjectHarness.Rows(new SdtTerminologyRow("participation mode", "en", Id(Limit), "far away"))).Json().ShouldContain(Id(Limit));
        ObjectHarness.Read(ObjectTarget.Participation, fields, ObjectHarness.Rows(new SdtTerminologyRow("participation mode", "en", Id(Limit + 1), "far away"))).Refused().Code.ShouldBe("value-limit");
    }

    private const string DeepFragment =
        """{ "_type": "DV_QUANTITY", "magnitude": 1, "units": "kg", "other_reference_ranges": [ { "_type": "REFERENCE_RANGE", "meaning": { "_type": "DV_CODED_TEXT", "value": "m", "defining_code": { "_type": "CODE_PHRASE", "terminology_id": { "_type": "TERMINOLOGY_ID", "value": "local" }, "code_string": "@@" } }, "range": { "_type": "DV_INTERVAL", "lower": { "_type": "DV_QUANTITY", "magnitude": 1, "units": "kg" }, "lower_unbounded": false, "upper_unbounded": true, "lower_included": true, "upper_included": false } } ] }""";

    public static TheoryData<string> Fragments => new()
    {
        """{ "_type": "@@" }""",
        """{ "_type": "DV_QUANTITY", "magnitude": 1, "units": "kg", "normal_status": { "_type": "CODE_PHRASE", "terminology_id": { "_type": "TERMINOLOGY_ID", "value": "openehr" }, "code_string": "@@" } }""",
        """{ "_type": "DV_QUANTITY", "magnitude": 1, "units": "kg", "normal_status": { "_type": "CODE_PHRASE", "terminology_id": { "_type": "TERMINOLOGY_ID", "value": "@@" }, "code_string": "N" } }""",
        DeepFragment,
    };

    [Theory]
    [MemberData(nameof(Fragments))]
    public void GivenAFragmentWithAnIdentifierOverTheLimitAtAnyDepth_WhenRead_ThenValueLimitAtItsField(string fragment)
    {
        string over = fragment.Replace("@@", Id(Limit + 1), StringComparison.Ordinal);

        ValueHarness.Read("quantity", $$"""{ "|raw": {{over}} }""").Refused()
            .ShouldBe(ValueHarness.Issue("value-limit", LimitMessage, 0, "/", SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenAFragmentWithIdentifiersAtTheLimit_WhenRead_ThenItIsKept()
    {
        string fragment = DeepFragment.Replace("@@", Id(Limit), StringComparison.Ordinal);

        ValueHarness.Read("quantity", $$"""{ "|raw": {{fragment}} }""").Json().ShouldContain(Id(Limit));
    }

    [Theory]
    [InlineData("language")]
    [InlineData("territory")]
    public void GivenAContextLanguageOrTerritoryOverTheLimit_WhenRead_ThenValueLimitEvenWhereAnExplicitFieldOverridesIt(string field)
    {
        string over = WithFields($"\"ctx/{field}\": \"{Id(Limit + 1)}\"");
        string atLimit = WithFields($"\"ctx/{field}\": \"{Id(Limit)}\"");

        CompositionHarness.ReadFlat(ObservationTemplate, atLimit).IsSuccess.ShouldBeTrue();
        SdtIssue refusal = CompositionHarness.ReadFlat(ObservationTemplate, over).Refused();
        refusal.Code.ShouldBe("value-limit");
        refusal.Message.ShouldBe(LimitMessage);
    }

    [Fact]
    public void GivenASettingRowWhoseCodeIsOverTheLimit_WhenCtxSettingResolvesToIt_ThenValueLimitAndALongDisplayStillResolves()
    {
        string display = new('d', Limit + 1);
        string flat = CompositionReadTests.ObservationFlat
            .Replace($"\"{ObservationRoot}/context/setting|code\": \"225\",", string.Empty, StringComparison.Ordinal)
            .Replace($"\"{ObservationRoot}/context/setting|value\": \"home\",", string.Empty, StringComparison.Ordinal)
            .Replace($"\"{ObservationRoot}/context/setting|terminology\": \"openehr\",", string.Empty, StringComparison.Ordinal);
        string withSetting = flat.TrimEnd().TrimEnd('}') + $",\n\"ctx/setting\": \"{display}\"\n}}";

        Rm.Composition accepted = CompositionHarness.ReadFlat(ObservationTemplate, withSetting, Rows(new SdtTerminologyRow("setting", "en", "999", display))).Accepted();
        CompositionHarness.ReadFlat(ObservationTemplate, withSetting, Rows(new SdtTerminologyRow("setting", "en", Id(Limit + 1), display))).Refused().Code.ShouldBe("value-limit");

        accepted.Context!.Setting!.Value.ShouldBe(display);
        accepted.Context.Setting.DefiningCode!.CodeString.ShouldBe("999");
    }

    public static TheoryData<string> GraphIdentifiers => new() { "composition language code", "territory terminology", "element node id", "entry encoding code" };

    [Theory]
    [MemberData(nameof(GraphIdentifiers))]
    public void GivenACompositionWithAnIdentifierOverTheLimitAtAnyDepth_WhenWritten_ThenValueLimitBeforeAnyFieldIsWritten(string identifier)
    {
        Rm.Composition atLimit = WithIdentifier(identifier, Id(Limit));
        Rm.Composition over = WithIdentifier(identifier, Id(Limit + 1));

        // At the limit the identifier is admitted; a node id that matches no template node may still be refused otherwise.
        WriteCode(atLimit).ShouldNotBe("value-limit");
        CompositionHarness.WriteRefusal(ObservationTemplate, over)
            .ShouldBe(new SdtIssue("/", "value-limit", LimitMessage, SdtIssueSeverity.Error, SdtIssueKind.Limit));
        CompositionHarness.WriteRefusal(ObservationTemplate, over, structured: true).Code.ShouldBe("value-limit");
    }

    [Fact]
    public void GivenANodeWhoseGeneratedIdIsOverTheLimit_WhenItIsAWireKey_ThenGenerationSucceedsButReadingWritingAndExamplesRefuseIt()
    {
        WebTemplate shortName = LongNamed("Text");
        WebTemplate longName = LongNamed(new string('n', Limit + 1));
        WebTemplateNode element = longName.Tree.SelfAndDescendants().Single(node => node.Kind == WebTemplateNodeKind.ElementValue).ShouldNotBeNull();
        element.Id.Length.ShouldBe(Limit + 1);
        Rm.Composition composition = CompositionHarness.ReadFlat(shortName, NestedClusters.Flat(shortName, leaves: 1)).Accepted();

        CompositionHarness.ReadFlat(longName, NestedClusters.Flat(longName, leaves: 1)).Refused().Code.ShouldBe("key-length-limit");
        CompositionHarness.WriteRefusal(longName, composition).ShouldBe(new SdtIssue("/", "key-length-limit", LimitMessage, SdtIssueSeverity.Error, SdtIssueKind.Limit));
        CompositionHarness.WriteRefusal(longName, composition, structured: true).Code.ShouldBe("key-length-limit");
        ExampleHarness.Generate(RequiredNamed(new string('n', Limit + 1))).Refusal().Code.ShouldBe("key-length-limit");
        ExampleHarness.Generate(RequiredNamed(new string('n', Limit))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void GivenADefaultLanguageOverTheLimit_WhenTheOptionsAreBuilt_ThenItIsAProgrammerError()
    {
        new WebTemplateOptions { DefaultLanguage = Id(Limit) }.DefaultLanguage.ShouldBe(Id(Limit));
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { DefaultLanguage = Id(Limit + 1) });
    }

    private static string Id(int length) => new('x', length);

    private static SdtFormatOptions Rows(params SdtTerminologyRow[] rows) => new() { TerminologyRows = [.. rows] };

    private static string WithFields(string fields) =>
        CompositionReadTests.ObservationFlat.TrimEnd().TrimEnd('}') + ",\n" + fields + "\n}";

    private static Rm.Composition WithIdentifier(string identifier, string value)
    {
        Rm.Composition composition = CompositionHarness.Parse(CompositionReadTests.ObservationCanonical);
        var observation = (Rm.Observation)composition.Content![0];
        switch (identifier)
        {
            case "composition language code":
                composition.Language!.CodeString = value;
                break;
            case "territory terminology":
                composition.Territory!.TerminologyId!.Value = value;
                break;
            case "element node id":
                ((ItemTree)observation.Data!.Events![0].Data!).Items![0].ArchetypeNodeId = value;
                break;
            default:
                observation.Encoding!.CodeString = value;
                break;
        }

        return composition;
    }

    /// <summary>The code of the refusal writing <paramref name="composition"/> as FLAT, or <see langword="null"/> when it is written.</summary>
    private static string? WriteCode(Rm.Composition composition)
    {
        try
        {
            CompositionHarness.WriteFlat(ObservationTemplate, composition);
            return null;
        }
        catch (SdtWriteException refusal)
        {
            return refusal.Issue.Code;
        }
    }

    /// <summary>An entry whose required text element is named <paramref name="name"/>, so an example writes its id as a key.</summary>
    private static WebTemplate RequiredNamed(string name) =>
        ExampleOpt.Template(ExampleOpt.Entry(ExampleOpt.Item("at0001", OptXml.Complex("DV_TEXT", string.Empty, lower: 1)), OptXml.Term("at0000", "Entry") + OptXml.Term("at0001", name)));

    /// <summary>The nested-cluster template (one level) whose leaf element is named <paramref name="name"/>, so its id derives from it.</summary>
    private static WebTemplate LongNamed(string name)
    {
        string items = OptXml.Complex("CLUSTER", "at0001", OptXml.Multiple("items", OptXml.Element("at0999", upper: null)), upper: null);
        string terms = OptXml.Term("at0000", "Admin") + OptXml.Term("at0998", "Tree") + OptXml.Term("at0999", name) + OptXml.Term("at0001", "C1");
        string entry = OptXml.Root("ADMIN_ENTRY", "openEHR-EHR-ADMIN_ENTRY.sdt_nested.v1", OptXml.Single("data", OptXml.Complex("ITEM_TREE", "at0998", OptXml.Multiple("items", items), lower: 1), 1, 1), terms);
        return WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(entry)));
    }
}
