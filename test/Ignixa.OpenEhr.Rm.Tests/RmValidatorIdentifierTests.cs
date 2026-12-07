// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmValidatorIdentifierTests
{
    private const string Uuid = "8849182c-82ad-4088-a07f-48ead4180515";

    [Theory]
    [InlineData(Uuid + "::ehrdb::1")]
    [InlineData(Uuid + "::openEHRSys.example.com::2.1.3")]
    [InlineData("1.2.840.113549::sys::10")]
    [InlineData(Uuid + "::EMR_APP::1")]
    [InlineData(Uuid + "::org.example-health::2.01.1")]
    [InlineData(Uuid + "::sys::2.2147483648.1")]
    public void GivenValidObjectVersionId_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new ObjectVersionId { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(Uuid)]
    [InlineData(Uuid + "::ehrdb")]
    [InlineData(Uuid + "::ehrdb::0")]
    [InlineData(Uuid + "::ehrdb::1.2")]
    [InlineData("__THIS_SHOULD_BE_MODIFIED_BY_THE_TEST_::piri.ehrscape.com::1")]
    [InlineData("{{composition_version_uid}}")]
    [InlineData(Uuid + "::not@uid::1")]
    [InlineData(Uuid + "::sys:x::1")]
    [InlineData(Uuid + "::-sys::1")]
    [InlineData(Uuid + "::org.-bad::1")]
    [InlineData("org.-bad::sys::1")]
    [InlineData(Uuid + "::sys::1::2")]
    public void GivenInvalidObjectVersionId_WhenValidate_ThenReportsAtValue(string value)
    {
        var issue = RmValidator.Validate(new ObjectVersionId { Value = value }).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/value",
            "OBJECT_VERSION_ID",
            "value",
            "Attribute 'value' of OBJECT_VERSION_ID is not a valid OBJECT_VERSION_ID (object_id::creating_system_id::version_tree_id).") { Rule = "object_version_id.value" });
    }

    [Theory]
    [InlineData(Uuid)]
    [InlineData(Uuid + "::ehrdb::1")]
    [InlineData("1.2.840.113549")]
    [InlineData("openEHRSys.example.com::ext")]
    [InlineData("org.example-health::any text at all")]
    public void GivenValidHierObjectId_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new HierObjectId { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData(Uuid + "::")]
    [InlineData("::ext")]
    [InlineData("org.-bad::ext")]
    [InlineData("bad-::ext")]
    public void GivenInvalidHierObjectId_WhenValidate_ThenReportsAtValue(string value)
    {
        Issues(new HierObjectId { Value = value }).ShouldBe(["/value|HIER_OBJECT_ID|value|hier_object_id.value"]);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("12")]
    [InlineData("1.2.3")]
    [InlineData("01")]
    [InlineData("2.01.1")]
    [InlineData("2.2147483648.1")]
    [InlineData("99999999999999999999")]
    public void GivenBaseLexicalVersionTreeId_WhenValidate_ThenNoIssuesEvenWhereObjectVersionIdParseIsStricter(string value)
    {
        RmValidator.Validate(new VersionTreeId { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("1.2")]
    [InlineData("1.0.1")]
    [InlineData("1.2.3.4")]
    [InlineData("00")]
    [InlineData("1.00.1")]
    [InlineData("1..1")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("a")]
    public void GivenInvalidVersionTreeId_WhenValidate_ThenReportsAtValue(string value)
    {
        Issues(new VersionTreeId { Value = value }).ShouldBe(["/value|VERSION_TREE_ID|value|version_tree_id.value"]);
    }

    [Theory]
    [InlineData(Uuid)]
    [InlineData("8849182C-82AD-4088-A07F-48EAD4180515")]
    public void GivenValidUuid_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new Uuid { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("8849182c82ad4088a07f48ead4180515")]
    [InlineData("g849182c-82ad-4088-a07f-48ead4180515")]
    [InlineData("8849182c-82ad-4088-a07f-48ead418051")]
    [InlineData("{8849182c-82ad-4088-a07f-48ead4180515}")]
    public void GivenInvalidUuid_WhenValidate_ThenReportsAtValue(string value)
    {
        Issues(new Uuid { Value = value }).ShouldBe(["/value|UUID|value|uuid.value"]);
    }

    [Theory]
    [InlineData("1.2.840.113549")]
    [InlineData("2.16")]
    public void GivenValidIsoOid_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new IsoOid { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1..2")]
    [InlineData("1.2.")]
    [InlineData("a.b")]
    public void GivenInvalidIsoOid_WhenValidate_ThenReportsAtValue(string value)
    {
        Issues(new IsoOid { Value = value }).ShouldBe(["/value|ISO_OID|value|iso_oid.value"]);
    }

    [Theory]
    [InlineData("openEHRSys.example.com")]
    [InlineData("ehrdb")]
    [InlineData("my_host-1.example")]
    [InlineData("org.example-health")]
    [InlineData("EMR_APP")]
    [InlineData("3m.com")]
    public void GivenValidInternetId_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new InternetId { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("-bad.example.com")]
    [InlineData("a..b")]
    [InlineData("has space")]
    [InlineData("host/path")]
    [InlineData("org.-invalid")]
    [InlineData("org.invalid-")]
    [InlineData("a-.b")]
    [InlineData("_a")]
    [InlineData("a_")]
    public void GivenInvalidInternetId_WhenValidate_ThenReportsAtValue(string value)
    {
        Issues(new InternetId { Value = value }).ShouldBe(["/value|INTERNET_ID|value|internet_id.value"]);
    }

    [Theory]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v2")]
    [InlineData("openEHR-EHR-COMPOSITION.minimal.v1")]
    [InlineData("openEHR-EHR-SECTION.validation_section_test.v0")]
    [InlineData("openEHR-EHR-CLUSTER.nested2.v1")]
    [InlineData("openEHR-EHR-ITEM_TREE.nested.v1")]
    [InlineData("openEHR-EHR-OBSERVATION.lab_test-blood_glucose.v1")]
    [InlineData("openEHR-EHR-OBSERVATION.lab_test-blood_glucose-fasting.v12")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v1.0.0")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v1.1.0-rc.1")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v1.0.0-alpha")]
    [InlineData("org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1")]
    [InlineData("org.example-health::openEHR-EHR-OBSERVATION.blood_pressure.v1.0.0")]
    [InlineData("uk.nhs.digital::openEHR-EHR-CLUSTER.address.v1")]
    [InlineData("com.3m::openEHR-EHR-OBSERVATION.x.v1")]
    [InlineData("CEN-EN13606-ENTRY.problem.v1")]
    public void GivenValidArchetypeId_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new ArchetypeId { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("blood_pressure")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.2")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v1.0")]
    [InlineData("openEHR-EHR.blood_pressure.v1")]
    [InlineData("openEHR-EHR-OBSERVATION..v1")]
    [InlineData("openEHR-EHR-OBSERVATION.blood pressure.v1")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure-.v1")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v1 ")]
    [InlineData("org.-bad::openEHR-EHR-OBSERVATION.blood_pressure.v1")]
    [InlineData("org.bad-::openEHR-EHR-OBSERVATION.blood_pressure.v1")]
    [InlineData("org..bad::openEHR-EHR-OBSERVATION.blood_pressure.v1")]
    [InlineData("::openEHR-EHR-OBSERVATION.blood_pressure.v1")]
    public void GivenInvalidArchetypeId_WhenValidate_ThenReportsAtValue(string value)
    {
        var issue = RmValidator.Validate(new ArchetypeId { Value = value }).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/value",
            "ARCHETYPE_ID",
            "value",
            "Attribute 'value' of ARCHETYPE_ID is not a valid ARCHETYPE_ID ([namespace::]publisher-package-class.concept{-specialisation}.vN[.minor.patch][-qualifier]).") { Rule = "archetype_id.value" });
    }

    [Fact]
    public void GivenCompositionWithInvalidArchetypeIdInArchetypeDetails_WhenValidate_ThenReportsAtTheNestedPath()
    {
        var composition = RmSamples.Composition();
        composition.ArchetypeDetails = new Archetyped { ArchetypeId = new ArchetypeId { Value = "encounter" }, RmVersion = "1.1.0" };

        Issues(composition).ShouldBe(["/archetype_details/archetype_id/value|ARCHETYPE_ID|value|archetype_id.value"]);
    }

    [Fact]
    public void GivenNonBlankIdentifierStrings_WhenValidate_ThenNoIssues()
    {
        RmValidator.Validate(new TerminologyId { Value = "openehr" }).ShouldBeEmpty();
        RmValidator.Validate(new TemplateId { Value = "vital_signs.v1" }).ShouldBeEmpty();
        RmValidator.Validate(new GenericId { Value = "5152", Scheme = "MRN" }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void GivenBlankIdentifierStrings_WhenValidate_ThenReportsEachAsNotEmpty(string blank)
    {
        Issues(new TerminologyId { Value = blank }).ShouldBe(["/value|TERMINOLOGY_ID|value|terminology_id.value"]);
        Issues(new TemplateId { Value = blank }).ShouldBe(["/value|TEMPLATE_ID|value|template_id.value"]);
        Issues(new GenericId { Value = blank, Scheme = blank }).ShouldBe(
            ["/value|GENERIC_ID|value|generic_id.value", "/scheme|GENERIC_ID|scheme|generic_id.scheme"]);
    }

    [Fact]
    public void GivenBlankTerminologyId_WhenValidate_ThenTheMessageSaysNotEmpty()
    {
        var issue = RmValidator.Validate(new TerminologyId { Value = " " }).ShouldHaveSingleItem();

        issue.Message.ShouldBe("Attribute 'value' of TERMINOLOGY_ID must not be empty or whitespace.");
    }

    [Fact]
    public void GivenObjectRefWithNamespaceAndType_WhenValidate_ThenNoIssues()
    {
        RmValidator.Validate(ObjectRef("local", "ANY")).ShouldBeEmpty();
    }

    [Fact]
    public void GivenObjectRefWithBlankNamespaceAndType_WhenValidate_ThenReportsBoth()
    {
        Issues(ObjectRef("", " ")).ShouldBe(
            ["/namespace|OBJECT_REF|namespace|object_ref.namespace", "/type|OBJECT_REF|type|object_ref.type"]);
    }

    [Theory]
    [InlineData("PERSON")]
    [InlineData("ORGANISATION")]
    [InlineData("GROUP")]
    [InlineData("AGENT")]
    [InlineData("ROLE")]
    [InlineData("PARTY")]
    [InlineData("ACTOR")]
    public void GivenPartyRefWithAPartyType_WhenValidate_ThenNoIssues(string type)
    {
        RmValidator.Validate(PartyRef(type)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("PATIENT")]
    [InlineData("person")]
    [InlineData("ORGANIZATION")]
    public void GivenPartyRefWithAnotherType_WhenValidate_ThenReportsPartyRefType(string type)
    {
        Issues(PartyRef(type)).ShouldBe(["/type|PARTY_REF|type|party_ref.type"]);
    }

    [Fact]
    public void GivenPartyRefWithBlankType_WhenValidate_ThenReportsOnlyTheNotEmptyRule()
    {
        Issues(PartyRef(" ")).ShouldBe(["/type|PARTY_REF|type|object_ref.type"]);
    }

    [Fact]
    public void GivenLocatableWithBlankArchetypeNodeId_WhenValidate_ThenReportsLocatableRule()
    {
        var element = RmSamples.Element();
        element.ArchetypeNodeId = " ";

        Issues(element).ShouldBe(["/archetype_node_id|ELEMENT|archetype_node_id|locatable.archetype_node_id"]);
    }

    [Fact]
    public void GivenArchetypedWithBlankRmVersion_WhenValidate_ThenReportsRmVersion()
    {
        var valid = new Archetyped { ArchetypeId = new ArchetypeId { Value = "openEHR-EHR-COMPOSITION.minimal.v1" }, RmVersion = "1.1.0" };
        var blank = new Archetyped { ArchetypeId = new ArchetypeId { Value = "openEHR-EHR-COMPOSITION.minimal.v1" }, RmVersion = "" };

        RmValidator.Validate(valid).ShouldBeEmpty();
        Issues(blank).ShouldBe(["/rm_version|ARCHETYPED|rm_version|archetyped.rm_version"]);
    }

    [Fact]
    public void GivenAuditDetailsWithBlankSystemId_WhenValidate_ThenReportsSystemId()
    {
        RmValidator.Validate(Audit("ehrdb")).ShouldBeEmpty();
        Issues(Audit(" ")).ShouldBe(["/system_id|AUDIT_DETAILS|system_id|audit_details.system_id"]);
    }

    [Fact]
    public void GivenFeederAuditDetailsWithBlankSystemId_WhenValidate_ThenReportsSystemId()
    {
        RmValidator.Validate(new FeederAuditDetails { SystemId = "lab" }).ShouldBeEmpty();
        Issues(new FeederAuditDetails { SystemId = "" }).ShouldBe(["/system_id|FEEDER_AUDIT_DETAILS|system_id|feeder_audit_details.system_id"]);
    }

    [Fact]
    public void GivenPartyIdentifiedWithOnlyAName_WhenValidate_ThenNoIssues()
    {
        RmValidator.Validate(new PartyIdentified { Name = "Dr. A" }).ShouldBeEmpty();
        RmValidator.Validate(new PartyIdentified { ExternalRef = PartyRef("PERSON") }).ShouldBeEmpty();
        RmValidator.Validate(new PartyIdentified { Identifiers = [new DvIdentifier { Id = "1234" }] }).ShouldBeEmpty();
    }

    [Fact]
    public void GivenPartyIdentifiedWithNoNameIdentifiersOrExternalRef_WhenValidate_ThenReportsAtTheObjectPath()
    {
        var composition = RmSamples.Composition();
        composition.Composer = new PartyIdentified();

        var issue = RmValidator.Validate(composition).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/composer",
            "PARTY_IDENTIFIED",
            string.Empty,
            "PARTY_IDENTIFIED must have a name, identifiers or an external_ref.") { Rule = "party_identified.basic_validity" });
    }

    [Fact]
    public void GivenPartyIdentifiedWithBlankName_WhenValidate_ThenReportsName()
    {
        Issues(new PartyIdentified { Name = " " }).ShouldBe(["/name|PARTY_IDENTIFIED|name|party_identified.name"]);
    }

    [Fact]
    public void GivenActivityWithBlankActionArchetypeId_WhenValidate_ThenReportsIt()
    {
        RmValidator.Validate(Activity("openEHR-EHR-ACTION\\.medication\\.v1")).ShouldBeEmpty();
        Issues(Activity("")).ShouldBe(["/action_archetype_id|ACTIVITY|action_archetype_id|activity.action_archetype_id"]);
    }

    [Fact]
    public void GivenInstructionDetailsWithBlankActivityId_WhenValidate_ThenReportsIt()
    {
        RmValidator.Validate(InstructionDetails("activities[at0001]")).ShouldBeEmpty();
        Issues(InstructionDetails(" ")).ShouldBe(["/activity_id|INSTRUCTION_DETAILS|activity_id|instruction_details.activity_id"]);
    }

    private static IEnumerable<string> Issues(object root) =>
        RmValidator.Validate(root).Select(i => $"{i.Path}|{i.RmTypeName}|{i.AttributeName}|{i.Rule}");

    private static ObjectRef ObjectRef(string ns, string type) =>
        new() { Namespace = ns, Type = type, Id = new GenericId { Value = "5152", Scheme = "MRN" } };

    private static PartyRef PartyRef(string type) =>
        new() { Namespace = "DEMOGRAPHIC", Type = type, Id = new HierObjectId { Value = Uuid } };

    private static AuditDetails Audit(string systemId) => new()
    {
        SystemId = systemId,
        TimeCommitted = RmSamples.DateTime("2026-12-03T10:00:00Z"),
        ChangeType = new DvCodedText { Value = "creation", DefiningCode = RmSamples.Code("openehr", "249") },
        Committer = new PartySelf(),
    };

    private static Activity Activity(string actionArchetypeId) => new()
    {
        Name = RmSamples.Text("activity"),
        ArchetypeNodeId = "at0001",
        ActionArchetypeId = actionArchetypeId,
        Description = new ItemTree { Name = RmSamples.Text("tree"), ArchetypeNodeId = "at0002" },
    };

    private static InstructionDetails InstructionDetails(string activityId) => new()
    {
        InstructionId = new LocatableRef { Namespace = "local", Type = "INSTRUCTION", Id = new HierObjectId { Value = Uuid } },
        ActivityId = activityId,
    };
}
