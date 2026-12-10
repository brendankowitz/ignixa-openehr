// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Writing;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class BundleReferenceIntegrityTests
{
    private const string TargetUrl = "urn:uuid:aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
    private const string Base = "https://records.example/fhir/";
    private static readonly FhirWriteOrigin RefOrigin = new("alias mapping", new Model.SourceLocation("aliases.yml", 11, 5), "alias", "/source/alias");

    [Theory]
    [InlineData(TargetUrl, true)]
    [InlineData("Observation/a", true)]
    [InlineData(Base + "Observation/a", true)]
    [InlineData("Observation/a/_history/2", true)]
    [InlineData(Base + "Observation/a/_history/v1.3", true)]
    [InlineData("https://elsewhere.example/fhir/Observation/a/_history/2", false)]
    [InlineData("Observation/ab/_history/2", false)]
    [InlineData("Observation/a/_history/2/other", false)]
    [InlineData("https://elsewhere.example/fhir/Observation/a", false)]
    [InlineData("https://records.example/other/Observation/a", false)]
    [InlineData("Observation/ab", false)]
    public void GivenAWithheldTarget_WhenAnEarlierEntryReferencesIt_ThenOnlySameBundleReferencesAreRemoved(string text, bool removed)
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        var source = bundle.AddInlineEntry("Observation", WriterSession.Origin, "b", Base + "Observation/b").ShouldNotBeNull();
        session.Write(source, source.Root, "status", "final");
        var reference = source.Resolve(source.Root, "extension.where(url='urn:test:alias').value.ofType(Reference)", false, RefOrigin).ShouldNotBeNull();
        source.SetValue(reference, "Reference", new JsonObject
        {
            ["reference"] = text, ["display"] = "sample display", ["identifier"] = new JsonObject { ["value"] = "sample identifier" },
        }, null).ShouldBeTrue();
        bundle.AddEntry(Labelled("a", "#missing"), WriterSession.Origin, fullUrl: TargetUrl);

        var survivor = bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!;
        survivor.AsObject().ContainsKey("extension").ShouldBe(!removed);
        var drops = session.Issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.MappingName == "alias").ToArray();
        if (removed)
        {
            var drop = drops.ShouldHaveSingleItem();
            (drop.File, drop.Line, drop.Column, drop.OpenEhrPath, drop.FhirPath).ShouldBe(("aliases.yml", 11, 5, "/source/alias", "Observation.extension.valueReference.reference"));
            drop.Message.ShouldNotContain(text);
            drop.Message.ShouldNotContain("sample");
        }
        else
        {
            drops.ShouldBeEmpty();
            ((string?)survivor["extension"]![0]!["valueReference"]!["reference"]).ShouldBe(text);
            ((string?)survivor["extension"]![0]!["valueReference"]!["display"]).ShouldBe("sample display");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenANonSecurityOmission_WhenPruningInvalidatesAnotherEntriesLabel_ThenWithholdingPropagatesInEitherOrder(bool reverse)
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        JsonObject[] resources = [
            JsonNode.Parse("""{"resourceType":"Observation","id":"a","meta":{"versionId":false}}""")!.AsObject(),
            Labelled("b", "Observation/a"),
            JsonNode.Parse("""{"resourceType":"Observation","id":"c","focus":[{"reference":"Observation/b","display":"sample display"}]}""")!.AsObject(),
        ];
        foreach (var resource in reverse ? resources.Reverse() : resources)
        {
            bundle.AddEntry(resource, RefOrigin);
        }

        var survivor = bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"];
        survivor.ShouldBeJson("""{"resourceType":"Observation","id":"c"}""");
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(2);
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
    }

    [Theory]
    [InlineData("Observation/a")]
    [InlineData(Base + "Observation/a")]
    [InlineData(Base + "Observation/a/_history/42")]
    public void GivenAnOmittedEntryWithOnlyARestFullUrl_WhenItsRestIdentityIsReferenced_ThenTheReferenceIsRemoved(string reference)
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        var empty = bundle.AddInlineEntry("Observation", WriterSession.Origin, fullUrl: Base + "Observation/a");
        empty.ShouldNotBeNull(); // no content: never published, irrespective of security labels
        bundle.AddEntry(new JsonObject
        {
            ["resourceType"] = "Observation", ["id"] = "b", ["focus"] = new JsonArray(new JsonObject { ["reference"] = reference, ["display"] = "private" }),
        }, RefOrigin, fullUrl: Base + "Observation/b");

        var survivor = bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!;
        survivor.AsObject().ContainsKey("focus").ShouldBeFalse();
        session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.UnresolvedReference);
    }

    [Fact]
    public void GivenASuppliedNestedBundle_WhenItsTargetIsWithheld_ThenItsOwnSiblingReferencesArePruned()
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        var inner = new JsonObject
        {
            ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(
                new JsonObject { ["fullUrl"] = TargetUrl, ["resource"] = Labelled("a", "#missing") },
                new JsonObject { ["resource"] = JsonNode.Parse($$"""{"resourceType":"Observation","status":"final","focus":[{"reference":"{{TargetUrl}}","display":"sample"}]}""") }),
        };
        bundle.AddEntry(inner, RefOrigin);
        var nested = bundle.Build()["entry"]![0]!["resource"]!["entry"]!.AsArray();
        nested.ShouldHaveSingleItem()!["resource"].ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.focus.reference");
    }

    [Fact]
    public void GivenAnEmbeddedResourceInASibling_WhenItsLabelDependsOnAWithheldEntry_ThenTheSiblingIsAlsoWithheld()
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        bundle.AddEntry(Labelled("a", "#missing"), WriterSession.Origin, fullUrl: TargetUrl);
        bundle.AddEntry(new JsonObject
        {
            ["resourceType"] = "Parameters", ["parameter"] = new JsonArray(
                new JsonObject { ["name"] = "sample", ["resource"] = Labelled("embedded", TargetUrl) }),
        }, RefOrigin);
        bundle.Build().ContainsKey("entry").ShouldBeFalse();
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAMixedBaseSuppliedBundle_WhenEntryMetadataNamesAWithheldTarget_ThenTheReferringEntriesBaseApplies(bool contained)
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        var nested = JsonNode.Parse($$$"""
            {"resourceType":"Bundle","id":"inner","type":"collection","entry":[
             {"fullUrl":"{{{Base}}}Observation/b","extension":[{"url":"urn:test","valueReference":{"reference":"{{{Base}}}Observation/a"}}],
              "resource":{"resourceType":"Observation","id":"b","status":"final"}},
             {"fullUrl":"https://elsewhere.example/fhir/Observation/c","extension":[{"url":"urn:test","valueReference":{"reference":"{{{Base}}}Observation/a"}}],
              "resource":{"resourceType":"Observation","id":"c","status":"final"}}]}
            """)!.AsObject();
        nested["entry"]!.AsArray().Add(new JsonObject { ["fullUrl"] = TargetUrl, ["resource"] = Labelled("a", "#missing") });
        bundle.AddEntry(contained ? new JsonObject
        {
            ["resourceType"] = "Observation", ["contained"] = new JsonArray(nested), ["focus"] = new JsonArray(new JsonObject { ["reference"] = "#inner" }),
        } : nested, RefOrigin);

        var root = bundle.Build()["entry"]![0]!["resource"]!;
        var entries = (contained ? root["contained"]![0]! : root)["entry"]!.AsArray();
        entries.Count.ShouldBe(2);
        entries[0]!.AsObject().ContainsKey("extension").ShouldBeFalse();
        entries[1]!.AsObject().ContainsKey("extension").ShouldBeTrue();
    }

    [Fact]
    public void GivenAnInlineMappedId_WhenWithheldBeforeBuild_ThenReferencesUseThatIdAndKeepTheirOwnWriteOrigin()
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        var target = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        session.Write(target, target.Root, "id", "a");
        target.SetPrimitive(session.Resolve(target, target.Root, "meta.security"), "refused").ShouldBeFalse();
        var source = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
        session.Write(source, source.Root, "status", "final");
        var metadata = JsonNode.Parse("""{"extension":[{"url":"urn:test","valueReference":{"reference":"Observation/a","display":"sample"}}]}""")!.AsObject();
        var status = source.Resolve(source.Root, "status", false, RefOrigin).ShouldNotBeNull();
        source.SetValue(status, "code", JsonValue.Create("final"), metadata).ShouldBeTrue();

        bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"].ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        var issue = session.Issues.Single(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
        (issue.MappingName, issue.FhirPath).ShouldBe(("alias", "Observation._status.extension.valueReference.reference"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnEmptyMappedTarget_WhenItsOnlyCrossEntryReferenceIsDropped_ThenTheEngineReportsUnmapped(bool mismatchedRestClaim)
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", """
            - name: empty
              with: { fhir: '$resource.entry.resource' }
              reference: { resourceType: Patient, mappings: [] }
            - name: obs
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Observation
                mappings:
                  - name: status
                    with: { fhir: '$fhirRoot.status', value: final }
                  - name: subject
                    with: { fhir: '$fhirRoot.subject' }
                    manual:
                      - name: fields
                        fhir:
                          - { path: reference, value: 'Patient/a' }
                          - { path: display, value: 'sample display' }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var result = Run(repository, TestComposition(Observation()), new ToFhirContext
        {
            ResourceIdProvider = request => request.MappingName.EndsWith("/empty", StringComparison.Ordinal)
                ? (mismatchedRestClaim ? new ResourceIdentity("p", Base + "Patient/a") : new ResourceIdentity("a", null))
                : new ResourceIdentity("b", mismatchedRestClaim ? Base + "Observation/b" : null),
        });

        SingleResource(result).ShouldBeJson("""{"resourceType":"Observation","id":"b","status":"final"}""");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var drop = result.Issues.ShouldHaveSingleItem();
        (drop.Code, drop.MappingName, drop.FhirPath).ShouldBe((FhirConnectIssueCodes.UnresolvedReference, "subject", "Observation.subject.reference"));
        drop.OpenEhrPath.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void GivenAnEntryRejectedAtAddTime_WhenAnotherEntryNamesIt_ThenItsAliasesAreAlreadyWithheld()
    {
        var session = new WriterSession();
        var bundle = new FhirBundleBuilder(session.Issues);
        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","id":"a","meta":{},"meta":{}}""")!.AsObject(), WriterSession.Origin, fullUrl: TargetUrl);
        bundle.AddEntry(JsonNode.Parse($$"""
            {"resourceType":"Observation","status":"final","focus":[{"reference":"Observation/a"},{"reference":"{{TargetUrl}}"}]}
            """)!.AsObject(), RefOrigin);
        bundle.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"].ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.MappingName == "alias").ShouldBe(2);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "The generated reference graphs must be reproducible.")]
    public void GivenSeededCrossEntryGraphs_WhenPublishing_ThenEachSurvivorRetainsExactlyItsReferencesToLiveTargets()
    {
        var random = new Random(1004);
        for (var trial = 0; trial < 30; trial++)
        {
            var session = new WriterSession();
            var bundle = new FhirBundleBuilder(session.Issues);
            const int Count = 7;
            var withheld = Enumerable.Range(0, Count).Select(i => i == 0 || (i > 1 && random.Next(3) == 0)).ToArray();
            var expected = new Dictionary<string, List<JsonObject>>();
            var aliases = Enumerable.Range(0, Count).Select(i => $"urn:uuid:aaaaaaaa-aaaa-4aaa-8aaa-{i:D12}").ToArray();
            var dropped = 0;
            foreach (var i in Enumerable.Range(0, Count).OrderBy(_ => random.Next()))
            {
                var id = $"o{i}";
                var resource = withheld[i] ? Labelled(id, "#missing") : new JsonObject { ["resourceType"] = "Observation", ["id"] = id, ["status"] = "final" };
                var refs = new JsonArray();
                var keep = new List<JsonObject>();
                foreach (var target in Enumerable.Range(0, 6).Select(n => n == 0 ? 0 : random.Next(Count)))
                {
                    var text = random.Next(3) switch
                    {
                        0 => aliases[target],
                        1 => $"Observation/o{target}",
                        _ => $"Observation/o{target}/_history/{trial + 1}",
                    };
                    var edge = new JsonObject { ["reference"] = text, ["display"] = $"sample-{target}" };
                    refs.Add(edge);
                    if (!withheld[target])
                    {
                        keep.Add((JsonObject)edge.DeepClone());
                    }
                    else if (!withheld[i])
                    {
                        dropped++;
                    }
                }

                resource["focus"] = refs;
                bundle.AddEntry(resource, RefOrigin, fullUrl: aliases[i]);
                if (!withheld[i])
                {
                    expected.Add(id, keep);
                }
            }

            var emitted = bundle.Build()["entry"]!.AsArray().Select(e => e!["resource"]!).ToDictionary(r => (string)r["id"]!);
            emitted.Keys.ShouldBe(expected.Keys, ignoreOrder: true);
            foreach (var (id, edges) in expected)
            {
                JsonNode.DeepEquals(emitted[id]["focus"], edges.Count == 0 ? null : new JsonArray([.. edges])).ShouldBeTrue($"trial {trial}, owner {id}");
            }

            session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.focus.reference").ShouldBe(dropped);
        }
    }

    private static JsonObject Labelled(string id, string reference) => new()
    {
        ["resourceType"] = "Observation", ["id"] = id, ["status"] = "final",
        ["meta"] = new JsonObject { ["security"] = new JsonArray(new JsonObject
        {
            ["extension"] = new JsonArray(new JsonObject { ["url"] = "urn:test:label", ["valueReference"] = new JsonObject { ["reference"] = reference } }),
        }) },
    };
}
