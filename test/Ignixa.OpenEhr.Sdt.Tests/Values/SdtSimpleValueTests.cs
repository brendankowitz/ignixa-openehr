// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>The bare scalars, the identifier, and the types carried only by a fragment.</summary>
public class SdtSimpleValueTests
{
    private const string InvalidValue = "invalid-value";
    private const string InvalidValueMessage = "Invalid field value.";

    [Fact]
    public void GivenBareTrue_WhenRead_ThenDvBoolean() =>
        Read("boolean", """{ "": true }""").Json().ShouldBe("""{"_type":"DV_BOOLEAN","value":true}""");

    [Fact]
    public void GivenBareFalse_WhenRead_ThenFalseIsKeptNotAbsent() =>
        Read("boolean", """{ "": false }""").Json().ShouldBe("""{"_type":"DV_BOOLEAN","value":false}""");

    [Theory]
    [InlineData("\"true\"")]
    [InlineData("1")]
    public void GivenBooleanOfAnotherJsonKind_WhenRead_ThenInvalidValue(string token) =>
        Read("boolean", $$"""{ "": {{token}} }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 0));

    [Fact]
    public void GivenFalseBoolean_WhenRoundTripped_ThenTheBareFalseIsEmitted() =>
        RoundTrip("boolean", new DvBoolean { Value = false }).ShouldBe([" false"]);

    [Fact]
    public void GivenUnknownSuffixOnBoolean_WhenRead_ThenUnknownSuffixAtTheSuffix() =>
        Read("boolean", """{ "": true, "|magnitude": 1 }""").Refused()
            .ShouldBe(Issue("unknown-suffix", "Unknown attribute suffix.", 1, kind: SdtIssueKind.Suffix, span: (26, 9)));

    [Fact]
    public void GivenUriText_WhenRead_ThenItIsKeptExactly() =>
        Read("uri", """{ "": " http://x/a b " }""").Json().ShouldBe("""{"_type":"DV_URI","value":" http://x/a b "}""");

    [Fact]
    public void GivenEhrUriSlot_WhenRead_ThenTheConcreteTypeIsKept() =>
        Read("ehr_uri", """{ "": "ehr://1/x" }""").Json().ShouldBe("""{"_type":"DV_EHR_URI","value":"ehr://1/x"}""");

    [Fact]
    public void GivenUriAndEhrUri_WhenRoundTripped_ThenEachKeepsItsType()
    {
        RoundTrip("uri", new DvUri { Value = "http://x" }).ShouldBe([" \"http://x\""]);
        RoundTrip("ehr_uri", new DvEhrUri { Value = "ehr://1/x" }).ShouldBe([" \"ehr://1/x\""]);
    }

    [Fact]
    public void GivenEhrUriInAPlainUriSlot_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        Write("uri", new DvEhrUri { Value = "ehr://1/x" }).RequiresFragment.ShouldBeTrue();
        RoundTrip("uri", new DvEhrUri { Value = "ehr://1/x" }).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenUriWithoutValue_WhenWritten_ThenItNeedsAFragmentSinceNoFieldWouldCarryIt() =>
        Write("uri", new DvUri()).RequiresFragment.ShouldBeTrue();

    [Fact]
    public void GivenIdentifierSuffixes_WhenRead_ThenEachPartIsSet() =>
        Read("identifier", """{ "|id": "1", "|type": "t", "|issuer": "i", "|assigner": "a" }""").Json()
            .ShouldBe("""{"_type":"DV_IDENTIFIER","issuer":"i","assigner":"a","id":"1","type":"t"}""");

    [Fact]
    public void GivenBareIdentifier_WhenRead_ThenItIsTheId() =>
        Read("identifier", """{ "": "1" }""").Json().ShouldBe("""{"_type":"DV_IDENTIFIER","id":"1"}""");

    [Fact]
    public void GivenBareIdentifierAndId_WhenRead_ThenConflict() =>
        Read("identifier", """{ "": "1", "|id": "2" }""").Refused().ShouldBe(Issue("conflict", "Conflicting field assignments.", 1));

    [Fact]
    public void GivenIdentifierWithEmptyStrings_WhenRoundTripped_ThenEmptyIsNotAbsent() =>
        RoundTrip("identifier", new DvIdentifier { Id = string.Empty, Type = " t ", Issuer = "i" })
            .ShouldBe(["|id \"\"", "|type \" t \"", "|issuer \"i\""]);

    [Fact]
    public void GivenIdentifierWithoutId_WhenRead_ThenMissingRequired() =>
        Read("identifier", """{ "|type": "t", "|issuer": "i" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenIdentifierWithoutId_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var identifier = new DvIdentifier { Type = "t" };
        Write("identifier", identifier).RequiresFragment.ShouldBeTrue();
        RoundTrip("identifier", identifier).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenStringSlot_WhenReadAndRoundTripped_ThenTheTextIsKept()
    {
        WebTemplate allTypes = WebTemplateTrees.Generate(OptFixtures.AllTypes);
        SdtValueSlot slot = SdtValueSlot.Of(RmTypeRegistry.Get("ACTIVITY").FindAttribute("action_archetype_id")!, "STRING").ShouldNotBeNull();
        const string Root = "test_all_types.en.v1/test_all_types_2:0/section_2/section_3/test_all_types:0/current_activity/";
        ValueRead read = Read("action_archetype_id", """{ "": "/.*/" }""", template: allTypes, root: Root, slot: slot);
        read.Issue.ShouldBeNull();
        read.Value.ShouldBe("/.*/");
        SdtValueCodec.Write("/.*/", slot, new SdtValueScope(read.Ledger)).Fields.Select(field => field.Key + "=" + field.Value.Text).ShouldBe(["=/.*/"]);
    }

    [Fact]
    public void GivenStringSlotFragment_WhenRead_ThenInvalidRawSinceAPrimitiveHasNoFragment()
    {
        WebTemplate allTypes = WebTemplateTrees.Generate(OptFixtures.AllTypes);
        SdtValueSlot slot = SdtValueSlot.Of(RmTypeRegistry.Get("ACTIVITY").FindAttribute("action_archetype_id")!, "STRING").ShouldNotBeNull();
        const string Root = "test_all_types.en.v1/test_all_types_2:0/section_2/section_3/test_all_types:0/current_activity/";
        Read("action_archetype_id", """{ "|raw": { "_type": "DV_TEXT", "value": "x" } }""", template: allTypes, root: Root, slot: slot).Refused()
            .ShouldBe(Issue("invalid-raw", "Invalid canonical fragment.", 0));
    }

    [Fact]
    public void GivenStateFragment_WhenRead_ThenTheStateIsReadAsCanonical() =>
        Read("state", """{ "|raw": { "_type": "DV_STATE", "value": { "_type": "DV_CODED_TEXT", "value": "x", "defining_code": { "terminology_id": { "value": "local" }, "code_string": "at1" } }, "is_terminal": false } }""")
            .Json().ShouldBe("""{"_type":"DV_STATE","value":{"_type":"DV_CODED_TEXT","value":"x","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at1"}},"is_terminal":false}""");

    [Theory]
    [InlineData("state", """{ "": "x" }""")]
    [InlineData("scale", """{ "": 1 }""")]
    public void GivenFieldsOnATypeWithoutDescriptor_WhenRead_ThenUnknownField(string element, string fields) =>
        Read(element, fields).Refused().ShouldBe(Issue("unknown-key", "Unknown field.", 0));

    [Fact]
    public void GivenStateAndScale_WhenWritten_ThenEachNeedsAFragmentAndRoundTrips()
    {
        var state = new DvState
        {
            Value = new DvCodedText { Value = "x", DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "local" }, CodeString = "at1" } },
            IsTerminal = true,
        };
        RoundTrip("state", state).ShouldBe(["|raw"]);
        RoundTrip("scale", new DvScale { Value = 0.5, Symbol = state.Value }).ShouldBe(["|raw"]);
    }
}
