// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Sdt.Tests.Binding;
using Ignixa.OpenEhr.Sdt.Tests.Values;
using static Ignixa.OpenEhr.Sdt.Tests.Objects.ObjectHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Objects;

/// <summary>PARTY_PROXY selection, PARTY_IDENTIFIED and PARTY_RELATED parts, and the external reference.</summary>
public class SdtPartyObjectTests
{
    private const string Reference = """{"_type":"PARTY_REF","namespace":"EHR.NETWORK","type":"PERSON","id":{"_type":"GENERIC_ID","value":"1234-5678","scheme":"UUID"}}""";
    private const string Mother = """{"_type":"DV_CODED_TEXT","value":"mother","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"10"}}""";

    private static ObjectTarget Composer => ObjectTarget.Composer;

    [Fact]
    public void GivenNameOnly_WhenRead_ThenAnIdentifiedPartyWithoutWarnings()
    {
        ValueRead read = Read(Composer, """{ "|name": "Silvia Blake" }""");

        read.Json().ShouldBe("""{"_type":"PARTY_IDENTIFIED","name":"Silvia Blake"}""");
        read.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void GivenNameReferenceAndIdentifier_WhenRead_ThenTheReferenceTypeIsInferredWithAWarning()
    {
        ValueRead read = Read(Composer, """
            {
              "|name": "Silvia Blake",
              "|id": "1234-5678",
              "|id_scheme": "UUID",
              "|id_namespace": "EHR.NETWORK",
              "/_identifier:0|id": "122",
              "/_identifier:0|issuer": "issuer",
              "/_identifier:0|assigner": "assigner",
              "/_identifier:0|type": "type"
            }
            """);

        read.Json().ShouldBe("""{"_type":"PARTY_IDENTIFIED","external_ref":""" + Reference
            + ""","name":"Silvia Blake","identifiers":[{"_type":"DV_IDENTIFIER","issuer":"issuer","assigner":"assigner","id":"122","type":"type"}]}""");
        read.Warnings.ShouldBe([new SdtIssue("/composer", "assumed-reference", "Reference type was inferred.", SdtIssueSeverity.Warning, FieldOrdinal: 1)]);
    }

    [Fact]
    public void GivenReferenceWithoutScheme_WhenRead_ThenAHierarchicalIdWithoutAnInventedScheme() =>
        Read(Composer, """{ "|id": "1", "|id_namespace": "N" }""").Json()
            .ShouldBe("""{"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"N","type":"PERSON","id":{"_type":"HIER_OBJECT_ID","value":"1"}}}""");

    [Fact]
    public void GivenReferenceWithoutScheme_WhenReadWithAContextScheme_ThenAGenericId() =>
        Read(Composer, """{ "|id": "1", "|id_namespace": "N" }""", references: new SdtReferenceDefaults(null, "CTX")).Json()
            .ShouldBe("""{"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"N","type":"PERSON","id":{"_type":"GENERIC_ID","value":"1","scheme":"CTX"}}}""");

    [Fact]
    public void GivenIdWithoutNamespace_WhenRead_ThenMissingRequiredUnlessContextSuppliesIt()
    {
        Read(Composer, """{ "|id": "1" }""").Refused().ShouldBe(Issue(Composer, "missing-required", "Required field missing.", 0));
        Read(Composer, """{ "|id": "1" }""", references: new SdtReferenceDefaults("CTX-NS", null)).Json()
            .ShouldBe("""{"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"CTX-NS","type":"PERSON","id":{"_type":"HIER_OBJECT_ID","value":"1"}}}""");
    }

    [Theory]
    [InlineData("""{ "|id": "1" }""", new int[0])]
    [InlineData("""{ "|id": "1", "|id_scheme": "S" }""", new[] { 8 })]
    [InlineData("""{ "|id": "1", "|id_namespace": "N" }""", new[] { 7 })]
    [InlineData("""{ "|id": "1", "|id_namespace": "N", "|id_scheme": "S" }""", new[] { 7, 8 })]
    [InlineData("""{ "|name": "A" }""", new[] { 7, 8 })]
    public void GivenContextReferenceParts_WhenAnExplicitReferenceIsRead_ThenOnlyThePartsItLacksAreTaken(string fields, int[] untaken)
    {
        var references = new SdtReferenceDefaults("CTX-NS", "CTX-S", namespaceOrdinal: 7, schemeOrdinal: 8);

        Read(Composer, fields, references: references).Issue.ShouldBeNull();

        references.Untaken().ShouldBe(untaken);
    }

    [Fact]
    public void GivenContextReferenceParts_WhenAWorkflowIdLackingBothIsRead_ThenBothAreTaken()
    {
        var references = new SdtReferenceDefaults("CTX-NS", "CTX-S", 1, 2);

        Read(ObjectTarget.WorkflowId, """{ "|id": "1", "|type": "T" }""", references: references).Issue.ShouldBeNull();

        references.Untaken().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{ "|name": "A", "|id_namespace": "N" }""")]
    [InlineData("""{ "|name": "A", "|id_scheme": "S" }""")]
    public void GivenNamespaceOrSchemeWithoutId_WhenRead_ThenMissingRequired(string fields) =>
        Read(Composer, fields).Refused().ShouldBe(Issue(Composer, "missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenSelfType_WhenRead_ThenAPartySelfWithItsReference() =>
        Read(Composer, """{ "|_type": "PARTY_SELF", "|id": "1234-5678", "|id_scheme": "UUID", "|id_namespace": "EHR.NETWORK" }""").Json()
            .ShouldBe("""{"_type":"PARTY_SELF","external_ref":""" + Reference + "}");

    [Fact]
    public void GivenSelfTypeAlone_WhenRead_ThenAPartySelf() =>
        Read(ObjectTarget.Subject, """{ "|_type": "PARTY_SELF" }""").Json().ShouldBe("""{"_type":"PARTY_SELF"}""");

    [Fact]
    public void GivenSelfTypeWithAName_WhenRead_ThenTheNameIsAnUnknownSuffix() =>
        Read(Composer, """{ "|_type": "PARTY_SELF", "|name": "A" }""").Refused()
            .ShouldBe(Issue(Composer, "unknown-suffix", "Unknown attribute suffix.", 1, SdtIssueKind.Suffix, (30, 4)));

    [Fact]
    public void GivenTypeThatIsNoPartyOfTheSlot_WhenRead_ThenWrongType()
    {
        Read(Composer, """{ "|_type": "DV_TEXT", "|name": "A" }""").Refused().ShouldBe(Issue(Composer, "wrong-type", "Incompatible RM type.", 0));
        Read(ObjectTarget.Facility, """{ "|_type": "PARTY_SELF" }""").Refused().ShouldBe(Issue(ObjectTarget.Facility, "wrong-type", "Incompatible RM type.", 0));
    }

    [Fact]
    public void GivenRelationship_WhenRead_ThenARelatedParty() =>
        Read(Composer, """{ "|name": "Susan", "/_relationship|code": "10", "/_relationship|value": "mother", "/_relationship|terminology": "openehr" }""").Json()
            .ShouldBe("""{"_type":"PARTY_RELATED","name":"Susan","relationship":""" + Mother + "}");

    [Fact]
    public void GivenRelationshipOnAPartyTypedIdentified_WhenRead_ThenTheRelationshipIsAnUnknownField() =>
        Read(Composer, """{ "|_type": "PARTY_IDENTIFIED", "|name": "Susan", "/_relationship|code": "10" }""").Refused()
            .ShouldBe(Issue(Composer, "unknown-key", "Unknown field.", 2, SdtIssueKind.Segment, (30, 13)));

    [Fact]
    public void GivenRelationshipOnASelfParty_WhenRead_ThenTheRelationshipIsAnUnknownField() =>
        Read(ObjectTarget.Subject, """{ "|_type": "PARTY_SELF", "/_relationship|code": "10" }""").Refused()
            .ShouldBe(Issue(ObjectTarget.Subject, "unknown-key", "Unknown field.", 1, SdtIssueKind.Segment, (39, 13)));

    [Fact]
    public void GivenRelationshipOnAnIdentifiedSlot_WhenStaged_ThenUnknownKey() =>
        Staged.FlatRefusal(Template, """{ "minimal_action.en.v1/context/_health_care_facility/_relationship|code": "10" }""")
            .ShouldBe(Staged.Issue("unknown-key", "Unknown field.", "/context", SdtIssueKind.Segment, (51, 13), 0));

    [Fact]
    public void GivenRelatedTypeWithoutRelationship_WhenRead_ThenMissingRequired() =>
        Read(Composer, """{ "|_type": "PARTY_RELATED", "|name": "Susan" }""").Refused().ShouldBe(Issue(Composer, "missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenIdentifiedPartyWithoutIdentity_WhenRead_ThenMissingRequiredNotASelfParty() =>
        Read(Composer, """{ "|_type": "PARTY_IDENTIFIED" }""").Refused().ShouldBe(Issue(Composer, "missing-required", "Required field missing.", 0));

    [Fact]
    public void GivenIdentifierHole_WhenRead_ThenCardinality() =>
        Read(Composer, """{ "|name": "A", "/_identifier:1|id": "x" }""").Refused()
            .ShouldBe(new SdtIssue("/composer/identifiers[1]", "cardinality", "Invalid occurrence count.", SdtIssueSeverity.Error, SdtIssueKind.Index, new SdtSpan(42, 1), 1));

    [Theory]
    [InlineData("Facility", "ORGANISATION")]
    [InlineData("Provider", "PERSON")]
    [InlineData("Subject", "PERSON")]
    public void GivenReferenceInARole_WhenRead_ThenTheTypeFollowsTheRole(string role, string type)
    {
        ObjectTarget target = role switch { "Facility" => ObjectTarget.Facility, "Provider" => ObjectTarget.Provider, _ => ObjectTarget.Subject };
        Read(target, """{ "|name": "A", "|id": "1", "|id_namespace": "N" }""").Json()
            .ShouldContain($"\"type\":\"{type}\",");
    }

    [Fact]
    public void GivenComposerSelfFromContext_WhenReadWithReferenceFields_ThenAPartySelf() =>
        Read(Composer, """{ "|id": "1234-5678", "|id_scheme": "UUID", "|id_namespace": "EHR.NETWORK" }""", partySelf: true).Json()
            .ShouldBe("""{"_type":"PARTY_SELF","external_ref":""" + Reference + "}");

    [Fact]
    public void GivenComposerSelfFromContext_WhenReadWithAName_ThenConflict() =>
        Read(Composer, """{ "|name": "A", "|id": "1", "|id_namespace": "N" }""", partySelf: true).Refused()
            .ShouldBe(Issue(Composer, "conflict", "Conflicting field assignments.", 0));

    [Fact]
    public void GivenIdentifiedParty_WhenRoundTripped_ThenEveryPartIsEmitted() =>
        RoundTrip(Composer, new PartyIdentified
        {
            Name = "Silvia Blake",
            ExternalRef = Reference("1234-5678", "UUID", "EHR.NETWORK", "PERSON"),
            Identifiers = [new DvIdentifier { Id = "122", Issuer = "i" }],
        }).ShouldBe(
        [
            "|name \"Silvia Blake\"",
            "|id \"1234-5678\"",
            "|id_namespace \"EHR.NETWORK\"",
            "|id_scheme \"UUID\"",
            "/_identifier:0|id \"122\"",
            "/_identifier:0|issuer \"i\"",
        ]);

    [Fact]
    public void GivenRelatedParty_WhenRoundTripped_ThenTheRelationshipIsEmitted() =>
        RoundTrip(Composer, new PartyRelated { Name = "Susan", Relationship = Coded("openehr", "10", "mother") }).ShouldBe(
        [
            "|name \"Susan\"",
            "/_relationship|code \"10\"",
            "/_relationship|value \"mother\"",
            "/_relationship|terminology \"openehr\"",
        ]);

    [Fact]
    public void GivenSelfParty_WhenRoundTripped_ThenItsTypeIsEmittedUnlessContextDeclaresIt()
    {
        var self = new PartySelf { ExternalRef = Reference("1", null, "N", "PERSON") };
        RoundTrip(ObjectTarget.Subject, self).ShouldBe(["|_type \"PARTY_SELF\"", "|id \"1\"", "|id_namespace \"N\""]);
        RoundTrip(Composer, self, partySelf: true).ShouldBe(["|id \"1\"", "|id_namespace \"N\""]);
    }

    [Theory]
    [MemberData(nameof(UnrepresentableParties))]
    public void GivenPartyTheFieldsCannotCarry_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(string role, PartyProxy party)
    {
        ObjectTarget target = role == "Facility" ? ObjectTarget.Facility : Composer;
        Write(target, party).RequiresFragment.ShouldBeTrue();
        RoundTrip(target, party).ShouldBe(["|raw"]);
    }

    public static TheoryData<string, PartyProxy> UnrepresentableParties() => new()
    {
        { "Composer", new PartyIdentified { Name = "A", ExternalRef = Reference("1", "S", "N", "ORGANISATION") } },
        { "Composer", new PartyIdentified { Name = "A", ExternalRef = new PartyRef { Namespace = "N", Type = "PERSON", Id = new GenericId { Value = "1" } } } },
        { "Composer", new PartyIdentified { Name = "A", ExternalRef = new PartyRef { Type = "PERSON", Id = new HierObjectId { Value = "1" } } } },
        { "Composer", new PartyIdentified() },
        { "Composer", new PartyRelated { Name = "A" } },
        { "Composer", new PartyIdentified { Name = "A", ExternalRef = new PartyRef { Namespace = "N", Type = "PERSON", Id = new ObjectVersionId { Value = "1::s::1" } } } },
        { "Facility", new PartyRelated { Name = "A", Relationship = Coded("openehr", "10", "mother") } },
    };

    [Fact]
    public void GivenNonSelfPartyInASelfDeclaredSlot_WhenWritten_ThenItNeedsAFragment() =>
        Write(Composer, new PartyIdentified { Name = "A" }, partySelf: true).RequiresFragment.ShouldBeTrue();
}
