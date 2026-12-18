// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtOrdinalIntervalValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtTextValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>
/// Typed fragments (<c>|raw</c>): what a fragment must be, how its size and nesting are bounded, that its errors never
/// repeat the input; and the loss-policy cases of design section 6 that concern data values, each pinned as a round trip.
/// </summary>
public class SdtValueFragmentTests
{
    private const string Canary = "CANARY-7f3e";
    private const string InvalidRaw = "invalid-raw";
    private const string InvalidRawMessage = "Invalid canonical fragment.";

    [Fact]
    public void GivenOrdinalWithExternalSymbolTerminologyForALocalRow_WhenWritten_ThenTheOrdinalIsAFragmentAndRoundTrips()
    {
        DvOrdinal ordinal = Ordinal("SNOMED-CT", "at0101", "First", 1);
        Write("ordinal", ordinal).RequiresFragment.ShouldBeTrue();
        RoundTrip("ordinal", ordinal).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenUnconstrainedOrdinalWithExternalSymbolTerminology_WhenWritten_ThenItIsAFragmentSinceLocalWouldBeAssumed() =>
        RoundTrip("free_ordinal", Ordinal("SNOMED-CT", "1", "One", 1)).ShouldBe(["|raw"]);

    [Fact]
    public void GivenUnconstrainedLocalOrdinal_WhenWritten_ThenTheFieldsCarryIt() =>
        RoundTrip("free_ordinal", Ordinal("local", "1", "One", 1)).ShouldBe(["|ordinal 1", "|code \"1\"", "|value \"One\""]);

    [Fact]
    public void GivenOrdinalOfAnUnlistedCode_WhenWritten_ThenItIsAFragmentSinceNoTerminologyWouldBeDerived() =>
        RoundTrip("ordinal", Ordinal("local", "at0199", "Other", 9)).ShouldBe(["|raw"]);

    [Theory]
    [MemberData(nameof(RicherSymbols))]
    public void GivenOrdinalWhoseSymbolHasRicherCodeMetadata_WhenWritten_ThenTheOrdinalIsAFragmentAndRoundTrips(DvOrdinal ordinal)
    {
        Write("ordinal", ordinal).RequiresFragment.ShouldBeTrue();
        RoundTrip("ordinal", ordinal).ShouldBe(["|raw"]);
    }

    public static TheoryData<DvOrdinal> RicherSymbols()
    {
        DvOrdinal preferred = Ordinal("local", "at0101", "First", 1);
        preferred.Symbol!.DefiningCode!.PreferredTerm = "Erste";
        DvOrdinal mapped = Ordinal("local", "at0101", "First", 1);
        mapped.Symbol!.Mappings = [new TermMapping { Match = '=', Target = Phrase("SNOMED-CT", "1") }];
        DvOrdinal formatted = Ordinal("local", "at0101", "First", 1);
        formatted.Symbol!.Formatting = "f";
        return [preferred, mapped, formatted];
    }

    [Fact]
    public void GivenCodedTextWhoseMappingNeedsAFragment_WhenWritten_ThenOnlyTheMappingIsRaw()
    {
        DvCodedText coded = Coded("local", "at0101", "First");
        coded.Mappings = [new TermMapping { Match = '=', Target = Phrase("SNOMED-CT", "1"), Purpose = new DvCodedText { Value = "no code" } }];
        RoundTrip("coded", coded).ShouldBe(
        [
            "|code \"at0101\"",
            "|value \"First\"",
            "|terminology \"local\"",
            "/_mapping:0|match \"=\"",
            "/_mapping:0/target|code \"1\"",
            "/_mapping:0/target|terminology \"SNOMED-CT\"",
            """/_mapping:0/purpose|raw {"_type":"DV_CODED_TEXT","value":"no code"}""",
        ]);
    }

    [Fact]
    public void GivenFragmentWithTypeLast_WhenRead_ThenItIsAccepted() =>
        Read("boolean", """{ "|raw": { "value": false, "_type": "DV_BOOLEAN" } }""").Json().ShouldBe("""{"_type":"DV_BOOLEAN","value":false}""");

    [Theory]
    [InlineData("""{ "value": true }""")]
    [InlineData("""{ "_type": 1, "value": true }""")]
    [InlineData("""{ "_type": "DV_BOOLEAN", "_type": "DV_BOOLEAN", "value": true }""")]
    [InlineData("""{ "_type": "DV_BOOLEAN", "value": true, "unknown": 1 }""")]
    [InlineData("""{ "_type": "DV_BOOLEAN", "value": true, "value": false }""")]
    [InlineData("""{ "_type": "DV_BOOLEAN" }""")]
    [InlineData("""{ "_type": "DV_BOOLEAN", "value": "true" }""")]
    public void GivenFragmentThatIsNotCanonical_WhenRead_ThenInvalidRaw(string fragment) =>
        Read("boolean", $$"""{ "|raw": {{fragment}} }""").Refused().ShouldBe(Issue(InvalidRaw, InvalidRawMessage, 0));

    [Theory]
    [InlineData("DV_TEXT")]
    [InlineData("DV_DATA_VALUE")]
    [InlineData("NOT_A_TYPE")]
    public void GivenFragmentOfAnotherType_WhenRead_ThenWrongType(string type) =>
        Read("boolean", $$"""{ "|raw": { "_type": "{{type}}", "value": "x" } }""").Refused().ShouldBe(Issue("wrong-type", "Incompatible RM type.", 0));

    [Fact]
    public void GivenFragmentOfASubtype_WhenRead_ThenTheSubtypeIsKept() =>
        Read("text", """{ "|raw": { "_type": "DV_CODED_TEXT", "value": "x", "defining_code": { "terminology_id": { "value": "local" }, "code_string": "at1" } } }""")
            .Json().ShouldBe("""{"_type":"DV_CODED_TEXT","value":"x","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at1"}}""");

    [Fact]
    public void GivenTextOrCodedFragmentAtTheMergedLeaf_WhenRead_ThenEitherAlternativeIsRead()
    {
        Read("merged", """{ "|raw": { "_type": "DV_TEXT", "value": "free" } }""").Json().ShouldBe("""{"_type":"DV_TEXT","value":"free"}""");
        Read("merged", """{ "|raw": { "_type": "DV_CODED_TEXT", "value": "x", "defining_code": { "terminology_id": { "value": "local" }, "code_string": "at0101" } } }""")
            .Json().ShouldBe("""{"_type":"DV_CODED_TEXT","value":"x","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0101"}}""");
    }

    [Fact]
    public void GivenFragmentAtTheValueLimit_WhenRead_ThenNeedPassesAndNeedMinusOneIsRefused()
    {
        const string Fragment = """{"_type":"DV_BOOLEAN","value":true}""";
        Read("boolean", $$"""{ "|raw": {{Fragment}} }""", new SdtFormatOptions { MaxValueBytes = Fragment.Length }).Issue.ShouldBeNull();
        Read("boolean", $$"""{ "|raw": {{Fragment}} }""", new SdtFormatOptions { MaxValueBytes = Fragment.Length - 1 }).Refused()
            .ShouldBe(new SdtIssue("/", "value-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit, null, 0));
    }

    [Fact]
    public void GivenFragmentAtTheSerializerCeilingBelowTheEnclosingLevels_WhenRead_ThenNeedPassesTheDepthCheckAndNeedPlusOneIsRefused()
    {
        var options = new SdtFormatOptions { MaxDepth = 256 };
        int need = 256 - ValueDepth;
        Read("boolean", $$"""{ "|raw": {{Deep(need)}} }""", options).Refused().ShouldBe(Issue(InvalidRaw, InvalidRawMessage, 0));
        Read("boolean", $$"""{ "|raw": {{Deep(need + 1)}} }""", options).Refused()
            .ShouldBe(new SdtIssue("/", "depth-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit, null, 0));
    }

    [Fact]
    public void GivenInvalidValueAndFragmentHoldingACanary_WhenRefused_ThenNoIssuePartRepeatsIt()
    {
        SdtIssue[] issues =
        [
            Read("date", $$"""{ "": "{{Canary}}" }""").Refused(),
            Read("boolean", $$"""{ "": "{{Canary}}" }""").Refused(),
            Read("boolean", $$"""{ "|raw": { "_type": "DV_BOOLEAN", "value": true, "{{Canary}}": "{{Canary}}" } }""").Refused(),
            Read("boolean", $$"""{ "|raw": { "_type": "DV_BOOLEAN", "value": "{{Canary}}" } }""").Refused(),
            Read("boolean", $$"""{ "|raw": { "_type": "{{Canary}}", "value": true } }""").Refused(),
            Read("coded", $$"""{ "|code": "{{Canary}}" }""").Refused(),
        ];

        foreach (SdtIssue issue in issues)
        {
            issue.ToString().ShouldNotContain(Canary);
        }

        issues.Select(issue => issue.Code).ShouldBe(["invalid-value", "invalid-value", InvalidRaw, InvalidRaw, "wrong-type", "unresolved-term"]);
    }

    [Fact]
    public void GivenTheWorkAReadNeeds_WhenTheBudgetIsNeedOrNeedMinusOne_ThenItPassesOrIsRefused()
    {
        const string Fields = """{ "|magnitude": 1, "|unit": "kg", "/_normal_range/lower|magnitude": 0, "/_normal_range/lower|unit": "kg", "/_normal_range|upper_unbounded": true }""";
        long need = Read("quantity", Fields).Ledger.Work;
        Read("quantity", Fields, new SdtFormatOptions { MaxWorkUnits = (int)need }).Issue.ShouldBeNull();
        SdtIssue refusal = Read("quantity", Fields, new SdtFormatOptions { MaxWorkUnits = (int)need - 1 }).Refused();
        (refusal.Code, refusal.Message, refusal.Kind).ShouldBe(("work-limit", "Format limit exceeded.", SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenValueWithAnUnpairedSurrogate_WhenWritten_ThenItNeedsAFragmentThatIsItselfUnrepresentable()
    {
        var text = new DvText { Value = "a\ud800" };
        SdtValueEmission emission = Write("text", text);
        emission.RequiresFragment.ShouldBeTrue();
        using var writer = new System.Text.Json.Utf8JsonWriter(new System.Buffers.ArrayBufferWriter<byte>());
        Should.Throw<Formats.Fields.SdtRefusalException>(() => SdtRawFragment.Write(writer, text, "/value"))
            .Issue.ShouldBe(new SdtIssue("/value", "unrepresentable", "No lossless field representation.", SdtIssueSeverity.Error));
    }

    /// <summary>A fragment <paramref name="depth"/> levels deep: the object and nested arrays below an unknown member.</summary>
    private static string Deep(int depth) =>
        new StringBuilder("""{"_type":"DV_BOOLEAN","value":true,"x":""").Append('[', depth - 1).Append(']', depth - 1).Append('}').ToString();
}
