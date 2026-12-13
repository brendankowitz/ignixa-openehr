// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The source adapter of the FHIR → openEHR direction (ADR 2612 decision 9): an explicitly R4-tagged
/// <see cref="ResourceJsonNode"/> is read through Ignixa.FhirPath over its typed R4 elements, and a bare resource is
/// the one entry of a virtual collection Bundle (D4).
/// </summary>
public class FhirSourceReaderContractTests
{
    private const string Observation = """{"resourceType":"Observation","id":"o1","status":"final","code":{"text":"bp"}}""";

    [Fact]
    public void GivenAnR4TaggedObservation_WhenRead_ThenItIsTheOnlyEntryOfAVirtualCollectionBundle()
    {
        var source = SourceFixture.Read(Observation);

        source.IsVirtualBundle.ShouldBeTrue();
        source.Issues.ShouldBeEmpty();
        source.Fidelity.ShouldBe(Fidelity.Lossless);
        source.Root.Element.InstanceType.ShouldBe("Bundle");
        source.Entries.Select(entry => (entry.ResourceType, entry.Id)).ShouldBe([("Observation", "o1")]);
        source.Select("type").Values().ShouldBe(["collection"]);
        source.Select("entry.resource.ofType(Observation).status").Values().ShouldBe(["final"]);
        source.Select("status", source.Entries[0].Element).Values().ShouldBe(["final"]);
    }

    [Fact]
    public void GivenAnR4Bundle_WhenRead_ThenTheBundleIsTheRootAndItsEntriesAreReadInWireOrder()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","id":"o","status":"final"}}]}
            """);

        source.IsVirtualBundle.ShouldBeFalse();
        source.Issues.ShouldBeEmpty();
        source.Entries.Select(entry => (entry.ResourceType, entry.Id)).ShouldBe([("Patient", "p"), ("Observation", "o")]);
        source.Select("entry.resource.id").Values().ShouldBe(["p", "o"]);
        source.Entries[1].Element.Owner.ShouldBeSameAs(source.Entries[1]);
    }

    [Theory]
    [InlineData("""{"resource":{"resourceType":"Patient","id":"p"},"link":[{"relation":"self","url":"http://x.example/Patient/p"}]}""")]
    [InlineData("""{"link":[{"relation":"self","url":"http://x.example/Patient/p"}],"resource":{"resourceType":"Patient","id":"p"}}""")]
    [InlineData("""{"resource":{"resourceType":"Patient","id":"p"},"search":{"mode":"match"},"link":[{"relation":"a","url":"http://x"},{"relation":"b","url":"http://y"}]}""")]
    public void GivenAnEntryWithLinksBeforeOrAfterItsResource_WhenRead_ThenTheResourceIsTheEntrysEitherWay(string entry)
    {
        var source = SourceFixture.Read("""{"resourceType":"Bundle","type":"collection","entry":[""" + entry + """
            ,{"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}}]}
            """);

        source.Entries.Select(read => read.ResourceType).ShouldBe(["Patient", "Observation"]);
        source.Select("subject.resolve()", source.Entries[1].Element).ShouldHaveSingleItem().Owner.ShouldBeSameAs(source.Entries[0]);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(FhirVersion.Unspecified)]
    [InlineData(FhirVersion.Stu3)]
    [InlineData(FhirVersion.R4B)]
    [InlineData(FhirVersion.R5)]
    public void GivenASourceNotExplicitlyTaggedR4_WhenRead_ThenItIsAFatalUnsupportedVersionWithNothingRead(FhirVersion? version)
    {
        var source = SourceFixture.Read(Observation, version);

        var issue = source.Issues.ShouldHaveSingleItem();
        issue.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
        issue.Code.ShouldBe(FhirConnectIssueCodes.UnsupportedFhirVersion);
        source.HasFatal.ShouldBeTrue();
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
        source.Entries.ShouldBeEmpty();
        source.Select("entry.resource").ShouldBeEmpty();
    }

    [Fact]
    public void GivenNoSource_WhenRead_ThenItIsAnArgumentError() =>
        Should.Throw<ArgumentNullException>(() => FhirSourceReader.Read(null!, CancellationToken.None));

    [Fact]
    public void GivenACancelledToken_WhenRead_ThenCancellationPropagates() =>
        Should.Throw<OperationCanceledException>(() => FhirSourceReader.Read(
            new ResourceJsonNode(JsonNode.Parse(Observation)!.AsObject(), FhirVersion.R4), new CancellationToken(canceled: true)));

    [Fact]
    public void GivenARead_WhenTheCallerChangesItsJsonAfterwards_ThenTheSourceIsUnchanged()
    {
        var json = JsonNode.Parse(Observation)!.AsObject();
        var source = SourceFixture.Read(json);

        json["status"] = "cancelled";

        source.Select("status", source.Entries[0].Element).Values().ShouldBe(["final"]);
    }

    [Theory]
    [InlineData("""{"status":"final"}""")]
    [InlineData("""{"resourceType":"NotAResource","status":"final"}""")]
    [InlineData("""{"resourceType":"DomainResource"}""")]
    [InlineData("""{"resourceType":7}""")]
    public void GivenJsonThatIsNotAnR4Resource_WhenRead_ThenNothingIsReadAndTheIssueIsPositionedAtResource(string json)
    {
        var source = SourceFixture.Read(json);

        source.Entries.ShouldBeEmpty();
        source.HasFatal.ShouldBeFalse();
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Resource")]);
    }
}
