// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Objects.ObjectHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Objects;

/// <summary>LINK, with a text or coded meaning; FEEDER_AUDIT and its details.</summary>
public class SdtLinkAndAuditObjectTests
{
    private const string Target = "ehr://ehr.network/347a5490-55ee-4da9-b91a-9bba710f730e";

    private static ObjectTarget Link => ObjectTarget.Link;

    private static ObjectTarget Audit => ObjectTarget.FeederAudit;

    [Fact]
    public void GivenLinkParts_WhenRead_ThenTextMeaningAndTypeAndAnEhrUriTarget() =>
        Read(Link, $$"""{ "|type": "problem", "|meaning": "problem related note", "|target": "{{Target}}" }""").Json()
            .ShouldBe($$$"""{"_type":"LINK","meaning":{"_type":"DV_TEXT","value":"problem related note"},"type":{"_type":"DV_TEXT","value":"problem"},"target":{"_type":"DV_EHR_URI","value":"{{{Target}}}"}}""");

    [Fact]
    public void GivenCodedMeaning_WhenRead_ThenTheMeaningIsACodedText() =>
        Read(Link, """{ "|type": "problem", "|target": "ehr://p", "|meaning|code": "related_to", "|meaning|value": "Related to", "|meaning|terminology": "local", "|meaning|preferred_term": "rel" }""").Json()
            .ShouldBe("""{"_type":"LINK","meaning":{"_type":"DV_CODED_TEXT","value":"Related to","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"related_to","preferred_term":"rel"}},"type":{"_type":"DV_TEXT","value":"problem"},"target":{"_type":"DV_EHR_URI","value":"ehr://p"}}""");

    [Theory]
    [InlineData("""{ "|type": "t", "|target": "ehr://p", "|meaning|code": "c", "|meaning|value": "V" }""", 3)]
    [InlineData("""{ "|type": "t", "|target": "ehr://p", "|meaning|code": "c", "|meaning|terminology": "local" }""", 3)]
    public void GivenCodedMeaningWithoutTerminologyOrDisplay_WhenRead_ThenUnresolvedTermNotAnInventedCodeSystem(string fields, int ordinal) =>
        Read(Link, fields).Refused().ShouldBe(Issue(Link, "unresolved-term", "Term cannot be resolved.", ordinal));

    [Fact]
    public void GivenCodedMeaningPartsWithoutCode_WhenRead_ThenMissingRequired() =>
        Read(Link, """{ "|type": "t", "|target": "ehr://p", "|meaning|value": "V", "|meaning|terminology": "local" }""").Refused()
            .ShouldBe(Issue(Link, "missing-required", "Required field missing.", 3));

    [Fact]
    public void GivenTextAndCodedMeaning_WhenRead_ThenConflict() =>
        Read(Link, """{ "|type": "t", "|target": "ehr://p", "|meaning": "m", "|meaning|code": "c" }""").Refused()
            .ShouldBe(Issue(Link, "conflict", "Conflicting field assignments.", 3));

    [Theory]
    [InlineData("""{ "|meaning": "m", "|target": "ehr://p" }""")]
    [InlineData("""{ "|type": "t", "|target": "ehr://p" }""")]
    [InlineData("""{ "|type": "t", "|meaning": "m" }""")]
    public void GivenLinkMissingAPart_WhenRead_ThenMissingRequired(string fields) =>
        Read(Link, fields).Refused().ShouldBe(Issue(Link, "missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenCodedMeaning_WhenRoundTripped_ThenTheMeaningCodedPartsAreEmitted() =>
        RoundTrip(Link, new Link { Type = new DvText { Value = "t" }, Meaning = Coded("local", "c", "V"), Target = new DvEhrUri { Value = "ehr://p" } }).ShouldBe(
        [
            "|type \"t\"",
            "|meaning|code \"c\"",
            "|meaning|value \"V\"",
            "|meaning|terminology \"local\"",
            "|target \"ehr://p\"",
        ]);

    [Fact]
    public void GivenTextMeaning_WhenRoundTripped_ThenTheMeaningIsBare() =>
        RoundTrip(Link, new Link { Type = new DvText { Value = "t" }, Meaning = new DvText { Value = "m" }, Target = new DvEhrUri { Value = "ehr://p" } })
            .ShouldBe(["|type \"t\"", "|meaning \"m\"", "|target \"ehr://p\""]);

    [Theory]
    [MemberData(nameof(UnrepresentableLinks))]
    public void GivenLinkTheFieldsCannotCarry_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(Link link) =>
        RoundTrip(Link, link).ShouldBe(["|raw"]);

    public static TheoryData<Link> UnrepresentableLinks() =>
    [
        new Link { Type = Coded("local", "c", "t"), Meaning = new DvText { Value = "m" }, Target = new DvEhrUri { Value = "ehr://p" } },
        new Link { Type = new DvText { Value = "t" }, Meaning = new DvText { Value = "m", Formatting = "f" }, Target = new DvEhrUri { Value = "ehr://p" } },
        new Link { Type = new DvText { Value = "t" }, Meaning = new DvText { Value = "m" } },
    ];

    [Fact]
    public void GivenFeederAudit_WhenRead_ThenEveryPartIsSet() =>
        Read(Audit, """
            {
              "/originating_system_audit|system_id": "orig",
              "/originating_system_audit|version_id": "final",
              "/originating_system_audit|time": "2021-12-21T16:02:58.0094262+01:00",
              "/originating_system_audit/location|name": "Org 1",
              "/originating_system_audit/subject|_type": "PARTY_SELF",
              "/originating_system_audit/provider|name": "Per 1",
              "/originating_system_item_id:0|id": "id1",
              "/originating_system_item_id:1|id": "id2",
              "/feeder_system_item_id:0|id": "id3",
              "/original_content": "Hello world!",
              "/original_content|formalism": "text/plain",
              "/feeder_system_audit|system_id": "feeder"
            }
            """).Json().ShouldBe(
            """{"_type":"FEEDER_AUDIT","originating_system_item_ids":[{"_type":"DV_IDENTIFIER","id":"id1"},{"_type":"DV_IDENTIFIER","id":"id2"}],"feeder_system_item_ids":[{"_type":"DV_IDENTIFIER","id":"id3"}],"original_content":{"_type":"DV_PARSABLE","value":"Hello world!","formalism":"text/plain"},"originating_system_audit":{"_type":"FEEDER_AUDIT_DETAILS","system_id":"orig","location":{"_type":"PARTY_IDENTIFIED","name":"Org 1"},"subject":{"_type":"PARTY_SELF"},"provider":{"_type":"PARTY_IDENTIFIED","name":"Per 1"},"time":{"_type":"DV_DATE_TIME","value":"2021-12-21T16:02:58.0094262+01:00"},"version_id":"final"},"feeder_system_audit":{"_type":"FEEDER_AUDIT_DETAILS","system_id":"feeder"}}""");

    [Fact]
    public void GivenFeederAuditWithoutOriginatingAudit_WhenRead_ThenMissingRequired() =>
        Read(Audit, """{ "/feeder_system_audit|system_id": "f" }""").Refused().ShouldBe(Issue(Audit, "missing-required", "Required field missing.", 0));

    [Fact]
    public void GivenAuditDetailsWithoutSystemId_WhenRead_ThenMissingRequired() =>
        Read(Audit, """{ "/originating_system_audit|version_id": "v" }""").Refused()
            .ShouldBe(new SdtIssue("/content[0]/feeder_audit/originating_system_audit", "missing-required", "Required field missing.", SdtIssueSeverity.Error, FieldOrdinal: 0));

    [Fact]
    public void GivenParsableAndMultimediaOriginalContent_WhenRead_ThenConflict() =>
        Read(Audit, """{ "/originating_system_audit|system_id": "o", "/original_content": "x", "/original_content|formalism": "f", "/original_content_multimedia": "u", "/original_content_multimedia|mediatype": "text/plain", "/original_content_multimedia|size": 1 }""")
            .Refused().ShouldBe(Issue(Audit, "conflict", "Conflicting field assignments.", 5));

    [Fact]
    public void GivenAuditTimeThatIsNoDateTime_WhenRead_ThenInvalidValue() =>
        Read(Audit, """{ "/originating_system_audit|system_id": "o", "/originating_system_audit|time": "yesterday" }""").Refused()
            .ShouldBe(new SdtIssue("/content[0]/feeder_audit/originating_system_audit", "invalid-value", "Invalid field value.", SdtIssueSeverity.Error, FieldOrdinal: 1));

    [Fact]
    public void GivenFeederAudit_WhenRoundTripped_ThenEveryPartIsAField() =>
        RoundTrip(Audit, new FeederAudit
        {
            OriginatingSystemItemIds = [new DvIdentifier { Id = "id1" }],
            OriginalContent = new DvMultimedia { Uri = new DvUri { Value = "u" }, MediaType = Phrase("IANA_media-types", "text/plain"), Size = 1 },
            OriginatingSystemAudit = new FeederAuditDetails
            {
                SystemId = "orig",
                Time = new DvDateTime { Value = "2021-12-21T16:02:58Z" },
                Provider = new PartyIdentified { Name = "Per 1" },
            },
        }).ShouldBe(
        [
            "/originating_system_item_id:0|id \"id1\"",
            "/original_content_multimedia \"u\"",
            "/original_content_multimedia|mediatype \"text/plain\"",
            "/original_content_multimedia|size 1",
            "/originating_system_audit|system_id \"orig\"",
            "/originating_system_audit|time \"2021-12-21T16:02:58Z\"",
            "/originating_system_audit/provider|name \"Per 1\"",
        ]);

    [Fact]
    public void GivenAuditDetailsWithOtherDetails_WhenWritten_ThenOnlyTheDetailsAreAFragment()
    {
        var audit = new FeederAudit
        {
            OriginatingSystemAudit = new FeederAuditDetails
            {
                SystemId = "orig",
                OtherDetails = new ItemTree { ArchetypeNodeId = "at1", Name = new DvText { Value = "d" } },
            },
        };

        RoundTrip(Audit, audit).ShouldBe(["/originating_system_audit|raw " + Values.ValueHarness.Json(audit.OriginatingSystemAudit)]);
    }
}
