// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using static Ignixa.OpenEhr.Sdt.Tests.Objects.ObjectHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Objects;

/// <summary><c>_uid</c>, OBJECT_REF and INSTRUCTION_DETAILS: identifiers whose class the text or the role decides.</summary>
public class SdtIdentifierObjectTests
{
    private static ObjectTarget Uid => ObjectTarget.Uid;

    private static ObjectTarget Workflow => ObjectTarget.WorkflowId;

    private static ObjectTarget Details => ObjectTarget.InstructionDetails;

    [Theory]
    [InlineData("8073f453-8095-44e6-8077-798609b32a2f::local.ehrbase.org::1", "OBJECT_VERSION_ID")]
    [InlineData("9fcc1c70-9349-444d-b9cb-8fa817697f5e", "HIER_OBJECT_ID")]
    [InlineData("1.2.3::ext", "HIER_OBJECT_ID")]
    [InlineData("a::b::c::d", "HIER_OBJECT_ID")]
    [InlineData("a::::1", "OBJECT_VERSION_ID")]
    public void GivenUidText_WhenRead_ThenThreeColonSeparatedPartsAreAVersionIdAndAnythingElseHierarchical(string text, string type) =>
        Read(Uid, $$"""{ "": "{{text}}" }""").Json().ShouldBe($$"""{"_type":"{{type}}","value":"{{text}}"}""");

    [Fact]
    public void GivenUidNumber_WhenRead_ThenInvalidValue() =>
        Read(Uid, """{ "": 1 }""").Refused().ShouldBe(Issue(Uid, "invalid-value", "Invalid field value.", 0));

    [Fact]
    public void GivenUidSuffix_WhenRead_ThenUnknownSuffixAtTheSuffix() =>
        Read(Uid, """{ "": "a", "|id": "b" }""").Refused().ShouldBe(Issue(Uid, "unknown-suffix", "Unknown attribute suffix.", 1, SdtIssueKind.Suffix, (36, 2)));

    [Fact]
    public void GivenUidOfEitherClassMatchingItsText_WhenRoundTripped_ThenTheBareTextIsEmitted()
    {
        RoundTrip(Uid, new HierObjectId { Value = "u" }).ShouldBe([" \"u\""]);
        RoundTrip(Uid, new ObjectVersionId { Value = "u::s::2" }).ShouldBe([" \"u::s::2\""]);
    }

    [Fact]
    public void GivenVersionLookingHierarchicalUid_WhenWritten_ThenItNeedsAFragmentThatKeepsTheClass()
    {
        var uid = new HierObjectId { Value = "u::s::1" };
        Write(Uid, uid).RequiresFragment.ShouldBeTrue();
        RoundTrip(Uid, uid).ShouldBe(["|raw"]);
        Read(Uid, """{ "|raw": { "_type": "HIER_OBJECT_ID", "value": "u::s::1" } }""").Json().ShouldBe("""{"_type":"HIER_OBJECT_ID","value":"u::s::1"}""");
    }

    [Fact]
    public void GivenVersionIdWithoutThreeParts_WhenWritten_ThenItNeedsAFragment() =>
        RoundTrip(Uid, new ObjectVersionId { Value = "u" }).ShouldBe(["|raw"]);

    [Fact]
    public void GivenUidWithoutValue_WhenWritten_ThenItNeedsAFragment() =>
        Write(Uid, new HierObjectId()).RequiresFragment.ShouldBeTrue();

    [Fact]
    public void GivenObjectRefParts_WhenRead_ThenAGenericIdReference() =>
        Read(Workflow, """{ "|id": "567", "|namespace": "HOSPITAL-NS", "|type": "ORGANISATION", "|scheme": "HS" }""").Json()
            .ShouldBe("""{"_type":"OBJECT_REF","namespace":"HOSPITAL-NS","type":"ORGANISATION","id":{"_type":"GENERIC_ID","value":"567","scheme":"HS"}}""");

    [Fact]
    public void GivenObjectRefIdSchemeAlias_WhenRead_ThenItIsTheScheme() =>
        Read(Workflow, """{ "|id": "567", "|namespace": "N", "|type": "T", "|id_scheme": "HS" }""").Json()
            .ShouldBe("""{"_type":"OBJECT_REF","namespace":"N","type":"T","id":{"_type":"GENERIC_ID","value":"567","scheme":"HS"}}""");

    [Fact]
    public void GivenObjectRefSchemeAndAlias_WhenRead_ThenConflict() =>
        Read(Workflow, """{ "|id": "1", "|namespace": "N", "|type": "T", "|scheme": "A", "|id_scheme": "A" }""").Refused()
            .ShouldBe(Issue(Workflow, "conflict", "Conflicting field assignments.", 4));

    [Fact]
    public void GivenObjectRefWithoutNamespaceOrScheme_WhenReadWithContextDefaults_ThenTheDefaultsFillThem() =>
        Read(Workflow, """{ "|id": "1", "|type": "T" }""", references: new SdtReferenceDefaults("CTX-NS", "CTX-S")).Json()
            .ShouldBe("""{"_type":"OBJECT_REF","namespace":"CTX-NS","type":"T","id":{"_type":"GENERIC_ID","value":"1","scheme":"CTX-S"}}""");

    [Theory]
    [InlineData("""{ "|namespace": "N", "|type": "T", "|scheme": "S" }""", 2)]
    [InlineData("""{ "|id": "1", "|type": "T", "|scheme": "S" }""", 2)]
    [InlineData("""{ "|id": "1", "|namespace": "N", "|type": "T" }""", 2)]
    [InlineData("""{ "|id": "1", "|namespace": "N", "|scheme": "S" }""", 2)]
    public void GivenObjectRefMissingAPart_WhenReadWithoutDefaults_ThenMissingRequiredNotAnInventedPart(string fields, int ordinal) =>
        Read(Workflow, fields).Refused().ShouldBe(Issue(Workflow, "missing-required", "Required field missing.", ordinal));

    [Fact]
    public void GivenObjectRef_WhenRoundTripped_ThenThePrimarySchemeSpellingIsEmitted() =>
        RoundTrip(Workflow, new ObjectRef { Namespace = "N", Type = "T", Id = new GenericId { Value = "1", Scheme = "S" } })
            .ShouldBe(["|id \"1\"", "|namespace \"N\"", "|type \"T\"", "|scheme \"S\""]);

    [Theory]
    [MemberData(nameof(UnrepresentableReferences))]
    public void GivenObjectRefTheFieldsCannotCarry_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(ObjectRef reference) =>
        RoundTrip(Workflow, reference).ShouldBe(["|raw"]);

    public static TheoryData<ObjectRef> UnrepresentableReferences() =>
    [
        new ObjectRef { Namespace = "N", Type = "T", Id = new HierObjectId { Value = "1" } },
        new ObjectRef { Namespace = "N", Type = "T", Id = new GenericId { Value = "1" } },
        new ObjectRef { Type = "T", Id = new GenericId { Value = "1", Scheme = "S" } },
        new PartyRef { Namespace = "N", Type = "T", Id = new GenericId { Value = "1", Scheme = "S" } },
    ];

    [Fact]
    public void GivenInstructionDetails_WhenRead_ThenALocalInstructionReferenceWithTheUidClassFromItsText() =>
        Read(Details, """{ "|composition_uid": "c::s::1", "|path": "/content[openEHR-EHR-INSTRUCTION.x.v1]", "|activity_id": "activities[at0001]" }""").Json()
            .ShouldBe("""{"_type":"INSTRUCTION_DETAILS","instruction_id":{"_type":"LOCATABLE_REF","namespace":"local","type":"INSTRUCTION","id":{"_type":"OBJECT_VERSION_ID","value":"c::s::1"},"path":"/content[openEHR-EHR-INSTRUCTION.x.v1]"},"activity_id":"activities[at0001]"}""");

    [Fact]
    public void GivenInstructionDetailsWithAMalformedPath_WhenRead_ThenInvalidPathPositionedInThePathWithoutEchoingIt()
    {
        const string Canary = "CANARY-7f3";
        SdtIssue issue = Read(Details, $$"""{ "|composition_uid": "c", "|path": "/content[{{Canary}}", "|activity_id": "a" }""").Refused();

        issue.ShouldBe(Issue(Details, "invalid-path", "Invalid archetype path.", 1, SdtIssueKind.Path, (9, 10)));
        issue.ToString().ShouldNotContain(Canary);
    }

    [Theory]
    [InlineData("""{ "|path": "/content", "|activity_id": "a" }""", 1)]
    [InlineData("""{ "|composition_uid": "c", "|activity_id": "a" }""", 1)]
    [InlineData("""{ "|composition_uid": "c", "|path": "/content" }""", 1)]
    public void GivenInstructionDetailsMissingAPart_WhenRead_ThenMissingRequired(string fields, int ordinal) =>
        Read(Details, fields).Refused().ShouldBe(Issue(Details, "missing-required", "Required field missing.", ordinal));

    [Fact]
    public void GivenInstructionDetails_WhenRoundTripped_ThenTheThreeSuffixesAreEmitted() =>
        RoundTrip(Details, Instruction(new HierObjectId { Value = "c" }, "local", "/content")).ShouldBe(["|composition_uid \"c\"", "|path \"/content\"", "|activity_id \"a\""]);

    [Theory]
    [MemberData(nameof(UnrepresentableDetails))]
    public void GivenInstructionDetailsTheFieldsCannotCarry_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(InstructionDetails details) =>
        RoundTrip(Details, details).ShouldBe(["|raw"]);

    public static TheoryData<InstructionDetails> UnrepresentableDetails() =>
    [
        Instruction(new HierObjectId { Value = "c" }, "other", "/content"),
        Instruction(new HierObjectId { Value = "c::s::1" }, "local", "/content"),
        Instruction(new HierObjectId { Value = "c" }, "local", "/content["),
        new InstructionDetails
        {
            InstructionId = new LocatableRef { Namespace = "local", Type = "INSTRUCTION", Id = new HierObjectId { Value = "c" }, Path = "/content" },
            ActivityId = "a",
            WfDetails = new ItemTree { ArchetypeNodeId = "at1", Name = new DvText { Value = "w" } },
        },
    ];

    private static InstructionDetails Instruction(UidBasedId id, string space, string path) => new()
    {
        InstructionId = new LocatableRef { Namespace = space, Type = "INSTRUCTION", Id = id, Path = path },
        ActivityId = "a",
    };
}
