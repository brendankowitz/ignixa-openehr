// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Type metadata beyond the wire code: profiles (SimpleQuantity) with their constraints, and Reference target profiles.</summary>
public class FhirTargetWriterProfileTests
{
    private const string Definitions = "http://hl7.org/fhir/StructureDefinition/";
    private static readonly string[] PerformerTargets = ["Practitioner", "PractitionerRole", "Organization", "CareTeam", "Patient", "RelatedPerson"];

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenHandles_WhenAskingElementTypes_ThenProfilesAndReferenceTargetsAreReported()
    {
        var writer = _session.Create("Observation");

        var low = writer.ElementTypes(_session.Resolve(writer, writer.Root, "referenceRange.low")).ShouldHaveSingleItem();
        (low.Code, low.Profile, low.TargetProfiles.Count).ShouldBe(("Quantity", Definitions + "SimpleQuantity", 0));
        var specimen = writer.ElementTypes(_session.Resolve(writer, writer.Root, "specimen")).ShouldHaveSingleItem();
        (specimen.Code, specimen.Profile).ShouldBe(("Reference", null));
        specimen.TargetProfiles.ShouldBe([Definitions + "Specimen"]);
        writer.ElementTypes(_session.Resolve(writer, writer.Root, "performer")).ShouldHaveSingleItem().TargetProfiles
            .ShouldBe(PerformerTargets.Select(name => Definitions + name).ToList());
    }

    [Fact]
    public void GivenSimpleQuantityElement_WhenWritingAConverterSimpleQuantity_ThenItIsWrittenAsItsWireQuantity()
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, "referenceRange.low"), "SimpleQuantity", JsonNode.Parse("""{"value":3.5,"unit":"mmol/L"}""")!, null).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","referenceRange":[{"low":{"value":3.5,"unit":"mmol/L"}}]}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("referenceRange.low", "Quantity", """{"value":1,"comparator":"<"}""")]
    [InlineData("referenceRange.low", "SimpleQuantity", """{"value":1,"comparator":"<"}""")]
    [InlineData("referenceRange", "BackboneElement", """{"high":{"comparator":">"}}""")]
    [InlineData("value.ofType(Range)", "Range", """{"low":{"value":1,"comparator":"<"}}""")]
    public void GivenSimpleQuantityElement_WhenAValueCarriesAComparator_ThenSchemaIssueAndNothingWritten(string path, string fhirType, string json)
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, path), fhirType, JsonNode.Parse(json)!, null).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Theory]
    [InlineData("referenceRange.where(low.comparator='<').text")]
    [InlineData("value.ofType(Range).where(high.comparator='>').low.value")]
    public void GivenWherePathThroughASimpleQuantity_WhenItComparesTheComparator_ThenSchemaIssueAndNothingWritten(string path)
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Fact]
    public void GivenSimpleQuantityElement_WhenResolvingItsComparator_ThenSchemaIssue()
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, "referenceRange.low.comparator", false, WriterSession.Origin).ShouldBeNull();
        _session.Write(writer, writer.Root, "value.ofType(Quantity).comparator", "<");

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation","valueQuantity":{"comparator":"<"}}""");
    }

    [Fact]
    public void GivenReferenceWithTargetProfiles_WhenReferencingAContainedOfAnotherType_ThenSchemaIssue()
    {
        var writer = _session.Create("Observation");
        var organization = writer.CreateContained("Organization", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, organization.Root, "name", "Lab");

        writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), organization).ShouldBeFalse();
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        _session.Issues.Clear();
        writer.SetReference(_session.Resolve(writer, writer.Root, "performer", createNew: true), organization).ShouldBeTrue();
        writer.SetReference(_session.Resolve(writer, writer.Root, "focus", createNew: true), organization).ShouldBeTrue();
        writer.SetReference(_session.Resolve(writer, writer.Root, "extension.value"), organization).ShouldBeTrue();
        _session.Write(writer, writer.Root, "extension.url", "http://example.org/lab");

        _session.Issues.ShouldBeEmpty();
        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Organization","id":"1","name":"Lab"}],
             "extension":[{"url":"http://example.org/lab","valueReference":{"reference":"#1"}}],
             "focus":[{"reference":"#1"}],"performer":[{"reference":"#1"}]}
            """);
    }
}
