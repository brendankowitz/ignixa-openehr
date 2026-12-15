// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class PostPruneLabelTests
{
    [Fact]
    public void GivenACommitmentBelowAContainedFrame_WhenItsReferenceIsPruned_ThenTheOwnerIsNotPublished()
    {
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddInlineEntry("Patient", WriterSession.Origin, "w").ShouldNotBeNull(); // Empty entry, never published.
        builder.AddEntry(JsonNode.Parse("""
            {"resourceType":"Observation","status":"final","contained":[
              {"resourceType":"Observation","id":"one","contained":[
                {"resourceType":"Patient","id":"two","meta":{"security":[{"code":"R","extension":[
                  {"url":"urn:test:condition","valueReference":{"reference":"Patient/w"}}]}]}}]}]}
            """)!.AsObject(), WriterSession.Origin);

        builder.Build().ContainsKey("entry").ShouldBeFalse();
        // The nested label moved to the top-level owner (dom-5); pruning changed it there.
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.FhirPath == "Observation.meta.security");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAResponseOutcomeWithoutAnEntryResource_WhenPruning_ThenOnlyAnIntactCommittedLabelMayBePublished(bool targetSurvives)
    {
        var target = new JsonObject { ["resourceType"] = "Patient", ["id"] = "w" };
        if (!targetSurvives)
        {
            target["meta"] = JsonNode.Parse("""{"security":[{}]}""");
        }

        var outcome = JsonNode.Parse("""
            {"resourceType":"OperationOutcome","meta":{"security":[{"code":"R","extension":[
              {"url":"urn:test:condition","valueReference":{"reference":"Patient/w"}}]}]},
             "issue":[{"severity":"information","code":"informational"}]}
            """)!.AsObject();
        var inner = new JsonObject
        {
            ["resourceType"] = "Bundle", ["type"] = "collection",
            ["entry"] = new JsonArray(new JsonObject { ["resource"] = target },
                new JsonObject { ["response"] = new JsonObject { ["status"] = "200", ["outcome"] = outcome } },
                new JsonObject { ["resource"] = new JsonObject { ["resourceType"] = "Patient", ["id"] = "q" } }),
        };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(inner, WriterSession.Origin);

        var members = builder.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!["entry"]!.AsArray();
        if (targetSurvives)
        {
            JsonNode.DeepEquals(members[1]!["response"]!["outcome"], outcome).ShouldBeTrue();
            session.Issues.ShouldBeEmpty();
        }
        else
        {
            var remaining = members.ShouldHaveSingleItem();
            ((string?)remaining!["resource"]!["id"]).ShouldBe("q");
            var loss = session.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.FhirPath == "OperationOutcome.meta.security");
            (loss.File, loss.Line, loss.Column).ShouldBe(("test.yml", 3, 5));
            session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
        }
    }

    [Fact]
    public void GivenABundleLabelNamingAnInnerEntry_WhenOnlyALaterPassWithholdsTheBundle_ThenReferencesToTheBundleArePruned()
    {
        // The inner entry loses its label to an outer omission; only the inner namespace's next pass drops the
        // Bundle's own label reference to it. The outer recheck then withholds the Bundle, and only another
        // outer pass removes the sibling's relationship to it.
        const string PatientUrl = "https://a.example/fhir/Patient/w";
        const string BundleUrl = "https://a.example/fhir/Bundle/b";
        var inner = JsonNode.Parse("""
            {"resourceType":"Bundle","id":"b","type":"collection",
             "meta":{"security":[{"code":"R","extension":[
               {"url":"urn:test:condition","valueReference":{"reference":"urn:uuid:bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"}}]}]},
             "entry":[{"fullUrl":"urn:uuid:bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb","resource":
               {"resourceType":"Observation","status":"final","code":{"text":"t"},"meta":{"security":[{"code":"R","extension":[
                 {"url":"urn:test:condition","valueReference":{"reference":"https://a.example/fhir/Patient/w"}}]}]}}}]}
            """)!.AsObject();
        var sibling = new JsonObject
        {
            ["resourceType"] = "Observation", ["id"] = "y", ["status"] = "final",
            ["focus"] = new JsonArray(new JsonObject { ["reference"] = BundleUrl }),
        };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddInlineEntry("Patient", WriterSession.Origin, "w", PatientUrl).ShouldNotBeNull(); // Empty entry, never published.
        builder.AddEntry(sibling, WriterSession.Origin, fullUrl: "https://a.example/fhir/Observation/y");
        builder.AddEntry(inner, WriterSession.Origin, fullUrl: BundleUrl);

        var only = builder.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!.AsObject();
        ((string?)only["id"]).ShouldBe("y");
        only.ContainsKey("focus").ShouldBeFalse();
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.FhirPath == "Bundle.meta.security");
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.focus.reference").ShouldBe(1);
    }
}
