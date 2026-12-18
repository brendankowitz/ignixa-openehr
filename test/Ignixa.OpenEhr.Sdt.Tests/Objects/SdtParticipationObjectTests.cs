// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Tests.Binding;
using Ignixa.OpenEhr.Sdt.Tests.Values;
using static Ignixa.OpenEhr.Sdt.Tests.Objects.ObjectHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Objects;

/// <summary>PARTICIPATION with its inlined performer, and the participation-mode term rows.</summary>
public class SdtParticipationObjectTests
{
    private const string Mode = """{"_type":"DV_CODED_TEXT","value":"not specified","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"193"}}""";

    private static ObjectTarget Target => ObjectTarget.Participation;

    [Fact]
    public void GivenParticipationWithATermRowForItsMode_WhenRead_ThenTheModeIsCodedAndThePerformerInlined()
    {
        ValueRead read = Read(Target, """
            {
              "|function": "requester",
              "|mode": "not specified",
              "|name": "Dr. Marcus Johnson",
              "|id": "199",
              "|id_scheme": "HOSPITAL-NS",
              "|id_namespace": "HOSPITAL-NS",
              "|identifiers_id:0": "122",
              "|identifiers_issuer:0": "issuer",
              "|identifiers_assigner:0": "assigner",
              "|identifiers_type:0": "type"
            }
            """, Rows(NotSpecified));

        read.Json().ShouldBe("""{"_type":"PARTICIPATION","function":{"_type":"DV_TEXT","value":"requester"},"mode":""" + Mode
            + ""","performer":{"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"HOSPITAL-NS","type":"PERSON","id":{"_type":"GENERIC_ID","value":"199","scheme":"HOSPITAL-NS"}},"name":"Dr. Marcus Johnson","identifiers":[{"_type":"DV_IDENTIFIER","issuer":"issuer","assigner":"assigner","id":"122","type":"type"}]}}""");
        read.Warnings.ShouldBe([new SdtIssue("/context/participations[0]/performer", "assumed-reference", "Reference type was inferred.", SdtIssueSeverity.Warning, FieldOrdinal: 3)]);
    }

    [Fact]
    public void GivenModeTextWithoutATermRow_WhenRead_ThenUnresolvedTermNotAnInventedCode() =>
        Read(Target, """{ "|function": "f", "|mode": "not specified", "|name": "A" }""").Refused()
            .ShouldBe(Issue(Target, "unresolved-term", "Term cannot be resolved.", 2));

    [Fact]
    public void GivenModeTextInAnotherLanguageThanTheRow_WhenRead_ThenUnresolvedTerm() =>
        Read(Target, """{ "|function": "f", "|mode": "not specified", "|name": "A" }""", Rows(NotSpecified), language: "de").Refused()
            .ShouldBe(Issue(Target, "unresolved-term", "Term cannot be resolved.", 2));

    [Fact]
    public void GivenTwoRowsDisplayingTheModeText_WhenRead_ThenUnresolvedTermSinceTheDisplayIsAmbiguous() =>
        Read(Target, """{ "|function": "f", "|mode": "not specified", "|name": "A" }""", Rows(NotSpecified, new SdtTerminologyRow("participation mode", "en", "999", "not specified"))).Refused()
            .ShouldBe(Issue(Target, "unresolved-term", "Term cannot be resolved.", 2));

    [Fact]
    public void GivenTheSameRowTwice_WhenRead_ThenItIsOneTerm() =>
        Read(Target, """{ "|function": "f", "|mode": "not specified", "|name": "A" }""", Rows(NotSpecified, NotSpecified with { })).Json()
            .ShouldContain(Mode);

    [Fact]
    public void GivenTermRowsAtTheArrayLimit_WhenRead_ThenTheyAreIndexedAndOneMoreIsRefused()
    {
        var other = new SdtTerminologyRow("participation mode", "en", "216", "face-to-face communication");
        Read(Target, """{ "|function": "f", "|mode": "not specified", "|name": "A" }""", new SdtFormatOptions { MaxArrayLength = 2, TerminologyRows = [NotSpecified, other] })
            .Json().ShouldContain(Mode);
        Read(Target, """{ "|function": "f", "|mode": "not specified", "|name": "A" }""", new SdtFormatOptions { MaxArrayLength = 2, TerminologyRows = [NotSpecified, other, new SdtTerminologyRow("participation mode", "en", "1", "x")] })
            .Refused().ShouldBe(new SdtIssue("/", "array-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenRelationship_WhenRead_ThenThePerformerIsARelatedParty() =>
        Read(Target, """{ "|function": "next of kin", "|name": "Susan Doe", "/relationship|code": "10", "/relationship|value": "mother", "/relationship|terminology": "openehr" }""").Json()
            .ShouldBe("""{"_type":"PARTICIPATION","function":{"_type":"DV_TEXT","value":"next of kin"},"performer":{"_type":"PARTY_RELATED","name":"Susan Doe","relationship":{"_type":"DV_CODED_TEXT","value":"mother","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"10"}}}}""");

    [Fact]
    public void GivenPerformerRelationshipSpelledAsAnAttribute_WhenStaged_ThenUnknownKey() =>
        Staged.FlatRefusal(Template, """{ "minimal_action.en.v1/context/_participation:0/_relationship|code": "10" }""")
            .ShouldBe(Staged.Issue("unknown-key", "Unknown field.", "/context", SdtIssueKind.Segment, (46, 13), 0));

    [Fact]
    public void GivenIdentifierIndicesWithAHole_WhenRead_ThenCardinalityAtTheHighestIndex() =>
        Read(Target, """{ "|function": "f", "|name": "A", "|identifiers_id:1": "x" }""").Refused()
            .ShouldBe(new SdtIssue("/context/participations[0]/performer/identifiers[1]", "cardinality", "Invalid occurrence count.", SdtIssueSeverity.Error, SdtIssueKind.Index, new SdtSpan(61, 1), 2));

    [Fact]
    public void GivenIdentifierPartsWithoutItsId_WhenRead_ThenMissingRequired() =>
        Read(Target, """{ "|function": "f", "|name": "A", "|identifiers_issuer:0": "x" }""").Refused()
            .ShouldBe(Issue(Target, "missing-required", "Required field missing.", 2));

    [Fact]
    public void GivenUnindexedIdentifierSuffix_WhenRead_ThenUnknownSuffix() =>
        Read(Target, """{ "|function": "f", "|name": "A", "|identifiers_id": "x" }""").Refused()
            .ShouldBe(Issue(Target, "unknown-suffix", "Unknown attribute suffix.", 2, SdtIssueKind.Suffix, (46, 14)));

    [Theory]
    [InlineData("""{ "|name": "A" }""", 0)]
    [InlineData("""{ "|function": "f" }""", 0)]
    [InlineData("""{ "|function": "f", "|mode": "not specified" }""", 1)]
    public void GivenParticipationWithoutFunctionOrPerformer_WhenRead_ThenMissingRequired(string fields, int ordinal) =>
        Read(Target, fields, Rows(NotSpecified)).Refused().ShouldBe(Issue(Target, "missing-required", "Required field missing.", ordinal));

    [Fact]
    public void GivenParticipation_WhenRoundTrippedWithTheModeRow_ThenEveryPartIsAFieldAndTheModeItsDisplay() =>
        RoundTrip(Target, Participation(Coded("openehr", "193", "not specified")), Rows(NotSpecified)).ShouldBe(
        [
            "|function \"requester\"",
            "|mode \"not specified\"",
            "|name \"Dr. Marcus Johnson\"",
            "|id \"199\"",
            "|id_namespace \"N\"",
            "|identifiers_id:0 \"122\"",
            "|identifiers_issuer:0 \"issuer\"",
            "|identifiers_id:1 \"123\"",
            "/relationship|code \"10\"",
            "/relationship|value \"mother\"",
            "/relationship|terminology \"openehr\"",
        ]);

    [Fact]
    public void GivenParticipationWithoutMode_WhenRoundTripped_ThenNoRowIsNeeded() =>
        RoundTrip(Target, Participation(null)).ShouldContain("|function \"requester\"");

    [Theory]
    [MemberData(nameof(UnrepresentableParticipations))]
    public void GivenParticipationTheFieldsCannotCarry_WhenWritten_ThenTheWholeParticipationIsAFragment(Participation participation)
    {
        Write(Target, participation, Rows(NotSpecified)).RequiresFragment.ShouldBeTrue();
        RoundTrip(Target, participation, Rows(NotSpecified)).ShouldBe(["|raw"]);
    }

    public static TheoryData<Participation> UnrepresentableParticipations()
    {
        Participation time = Participation(null);
        time.Time = new DvInterval<DvDateTime> { Lower = new DvDateTime { Value = "2026-01-01T00:00:00Z" }, LowerIncluded = true, LowerUnbounded = false, UpperUnbounded = true };
        Participation codedFunction = Participation(null);
        codedFunction.Function = Coded("local", "at1", "requester");
        Participation richMode = Participation(Coded("openehr", "193", "not specified"));
        richMode.Mode!.DefiningCode!.PreferredTerm = "x";
        Participation otherPair = Participation(Coded("openehr", "194", "not specified"));
        Participation self = Participation(null);
        self.Performer = new PartySelf();
        Participation anonymous = Participation(null);
        anonymous.Performer = new PartyIdentified();
        return [time, codedFunction, richMode, otherPair, self, anonymous];
    }

    [Fact]
    public void GivenModeWithoutARowToRestoreIt_WhenWritten_ThenTheParticipationIsAFragment() =>
        Write(Target, Participation(Coded("openehr", "193", "not specified"))).RequiresFragment.ShouldBeTrue();

    private static Participation Participation(DvCodedText? mode) => new()
    {
        Function = new DvText { Value = "requester" },
        Mode = mode,
        Performer = new PartyRelated
        {
            Name = "Dr. Marcus Johnson",
            ExternalRef = Reference("199", null, "N", "PERSON"),
            Identifiers = [new DvIdentifier { Id = "122", Issuer = "issuer" }, new DvIdentifier { Id = "123" }],
            Relationship = Coded("openehr", "10", "mother"),
        },
    };
}
