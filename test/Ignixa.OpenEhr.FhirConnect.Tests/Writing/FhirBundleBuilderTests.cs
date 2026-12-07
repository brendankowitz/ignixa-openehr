// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The collection Bundle of a conversion: entries in add order; a caller-supplied logical id becomes the resource id
/// (winning over a mapping-written one, with a warning) and a caller-supplied absolute fullUrl the entry's fullUrl.
/// </summary>
public class FhirBundleBuilderTests
{
    private const string Uuid = "6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b";

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenNoEntries_WhenBuilding_ThenAnEmptyCollectionBundle()
    {
        new FhirBundleBuilder(_session.Issues).Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
    }

    [Fact]
    public void GivenEntriesWithAndWithoutIdentity_WhenBuilding_ThenIdAndFullUrlAppearOnlyWhereSupplied()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var observation = Resource("""{"resourceType":"Observation","status":"final"}""");

        bundle.AddEntry(Resource("""{"resourceType":"DiagnosticReport","status":"final"}"""), WriterSession.Origin);
        bundle.AddEntry(observation, WriterSession.Origin, Uuid, FhirBundleBuilder.UuidFullUrl(Uuid.ToUpperInvariant()));
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, logicalId: "p-1.a");
        bundle.AddEntry(Resource("""{"resourceType":"Device","status":"active"}"""), WriterSession.Origin, fullUrl: "https://example.org/fhir/Device/d1");
        observation["status"] = "changed after adding";

        bundle.Build().ShouldBeJson($$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"DiagnosticReport","status":"final"}},
              {"fullUrl":"urn:uuid:{{{Uuid}}}","resource":{"resourceType":"Observation","id":"{{{Uuid}}}","status":"final"}},
              {"resource":{"resourceType":"Patient","id":"p-1.a","active":true}},
              {"fullUrl":"https://example.org/fhir/Device/d1","resource":{"resourceType":"Device","status":"active"}}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("has space", null)]
    [InlineData("under_score", null)]
    [InlineData("", null)]
    [InlineData("a0123456789012345678901234567890123456789012345678901234567890123", null)]
    [InlineData(null, "Patient/p1")]
    [InlineData(null, "not a uri")]
    public void GivenInvalidLogicalIdOrFullUrl_WhenAdding_ThenInvalidValueIssueAndTheEntryIsKeptWithoutIt(string? logicalId, string? fullUrl)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin, logicalId, fullUrl);

        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.File, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.InvalidValue, "test.yml", 3));
        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","active":true}}]}""");
    }

    [Fact]
    public void GivenResourceWithADifferentId_WhenAddedWithALogicalId_ThenTheCallerIdWinsWithAWarningThatEchoesNeither()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"written-id","active":true}"""), WriterSession.Origin, "caller-id");
        bundle.AddEntry(Resource("""{"resourceType":"Patient","id":"same","active":false}"""), WriterSession.Origin, "same");

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"caller-id","active":true}},
              {"resource":{"resourceType":"Patient","id":"same","active":false}}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirConflict, "Patient.id", 3));
        issue.Message.ShouldNotContain("written-id");
        issue.Message.ShouldNotContain("caller-id");
    }

    [Fact]
    public void GivenInlineMappingThatWritesAnotherId_WhenBuilding_ThenTheEntryIdWinsWithAWarningAndBuildDoesNotThrow()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var inlineOrigin = new FhirWriteOrigin("mapping 'bpSlot'", new Model.SourceLocation("bp.yml", 7, 9));
        var observation = bundle.AddInlineEntry("Observation", inlineOrigin, "entry-id", FhirBundleBuilder.UuidFullUrl(Uuid)).ShouldNotBeNull();
        _session.Write(observation, observation.Root, "id", "mapped-id");
        _session.Write(observation, observation.Root, "status", "final");

        bundle.Build().ShouldBeJson($$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:{{{Uuid}}}","resource":{"resourceType":"Observation","id":"entry-id","status":"final"}}]}
            """);
        var issue = _session.SingleIssue();
        (issue.Code, issue.File, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.FhirConflict, "bp.yml", 7, 9));
        issue.Message.ShouldNotContain("mapped-id");
    }

    [Fact]
    public void GivenInlineEntries_WhenBuilding_ThenTheyAreBuiltInAddOrderAndUnwrittenOnesAreLeftOut()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var first = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        bundle.AddInlineEntry("Observation", WriterSession.Origin, "unused").ShouldNotBeNull();
        bundle.AddEntry(Resource("""{"resourceType":"Patient","active":true}"""), WriterSession.Origin);
        var third = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(third, third.Root, "status", "amended");
        _session.Write(first, first.Root, "status", "final");

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","status":"final"}},
              {"resource":{"resourceType":"Patient","active":true}},
              {"resource":{"resourceType":"Observation","status":"amended"}}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUnknownInlineType_WhenAdding_ThenFatalIssueAndNoWriter()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddInlineEntry("Foo", WriterSession.Origin).ShouldBeNull();

        (_session.SingleIssue().Severity, _session.SingleIssue().Code).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirSchema));
        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
    }

    [Fact]
    public void GivenBuiltBundle_WhenSerializingThroughIgnixa_ThenTheTextMatches()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""{"resourceType":"Observation","status":"final"}"""), WriterSession.Origin);

        FhirJson.ToJson(bundle.Build()).ShouldBe("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}}]}""");
    }

    [Fact]
    public void GivenMisuse_WhenCalling_ThenProgrammerErrorsThrow()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        Should.Throw<ArgumentNullException>(() => new FhirBundleBuilder(null!));
        Should.Throw<ArgumentNullException>(() => bundle.AddEntry(null!, WriterSession.Origin));
        Should.Throw<ArgumentNullException>(() => bundle.AddEntry(Resource("""{"resourceType":"Patient"}"""), null!));
        Should.Throw<ArgumentNullException>(() => bundle.AddInlineEntry(null!, WriterSession.Origin));
        Should.Throw<ArgumentException>(() => bundle.AddEntry(Resource("""{"status":"final"}"""), WriterSession.Origin));
        Should.Throw<ArgumentException>(() => FhirBundleBuilder.UuidFullUrl("p-1"));
        bundle.Build();
        Should.Throw<InvalidOperationException>(() => bundle.Build());
        Should.Throw<InvalidOperationException>(() => bundle.AddEntry(Resource("""{"resourceType":"Patient"}"""), WriterSession.Origin));
    }

    private static JsonObject Resource(string json) => JsonNode.Parse(json)!.AsObject();
}
