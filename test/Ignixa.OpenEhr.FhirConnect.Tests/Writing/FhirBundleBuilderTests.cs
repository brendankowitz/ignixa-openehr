// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>The collection Bundle of a conversion: entries in add order, <c>fullUrl</c> only for caller-supplied ids, and inline entries.</summary>
public class FhirBundleBuilderTests
{
    private static readonly Guid FirstId = Guid.Parse("6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b");

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenNoEntries_WhenBuilding_ThenAnEmptyCollectionBundle()
    {
        new FhirBundleBuilder(_session.Issues).Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
    }

    [Fact]
    public void GivenEntriesWithAndWithoutId_WhenBuilding_ThenOnlyTheIdentifiedEntryHasAFullUrlAndAnId()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var report = JsonNode.Parse("""{"resourceType":"DiagnosticReport","status":"final"}""")!.AsObject();
        var observation = JsonNode.Parse("""{"resourceType":"Observation","status":"final"}""")!.AsObject();

        bundle.AddEntry(report);
        bundle.AddEntry(observation, FirstId);
        observation["status"] = "changed after adding";

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"DiagnosticReport","status":"final"}},
              {"fullUrl":"urn:uuid:6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b",
               "resource":{"resourceType":"Observation","id":"6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b","status":"final"}}]}
            """);
        observation.ShouldBeJson("""{"resourceType":"Observation","status":"changed after adding"}""");
    }

    [Fact]
    public void GivenResourceWithTheSameIdAsSupplied_WhenAdding_ThenItIsKept()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        bundle.AddEntry(JsonNode.Parse($$"""{"resourceType":"Patient","id":"{{FirstId}}","active":true}""")!.AsObject(), FirstId);

        bundle.Build()["entry"]![0]!["resource"]!.ShouldBeJson($$"""{"resourceType":"Patient","id":"{{FirstId}}","active":true}""");
    }

    [Fact]
    public void GivenInlineEntries_WhenBuilding_ThenTheyAreBuiltInAddOrderAndUnwrittenOnesAreLeftOut()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        var first = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        bundle.AddInlineEntry("Observation", WriterSession.Origin, FirstId).ShouldNotBeNull();
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","active":true}""")!.AsObject());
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
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","status":"final"}""")!.AsObject());

        FhirJson.ToJson(bundle.Build()).ShouldBe("""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}}]}""");
    }

    [Fact]
    public void GivenMisuse_WhenCalling_ThenProgrammerErrorsThrow()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);

        Should.Throw<ArgumentNullException>(() => new FhirBundleBuilder(null!));
        Should.Throw<ArgumentNullException>(() => bundle.AddEntry(null!));
        Should.Throw<ArgumentNullException>(() => bundle.AddInlineEntry(null!, WriterSession.Origin));
        Should.Throw<ArgumentException>(() => bundle.AddEntry(JsonNode.Parse("""{"status":"final"}""")!.AsObject()));
        Should.Throw<ArgumentException>(() => bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","id":"other"}""")!.AsObject(), FirstId));
        bundle.Build();
        Should.Throw<InvalidOperationException>(() => bundle.Build());
        Should.Throw<InvalidOperationException>(() => bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Patient"}""")!.AsObject()));
    }
}
