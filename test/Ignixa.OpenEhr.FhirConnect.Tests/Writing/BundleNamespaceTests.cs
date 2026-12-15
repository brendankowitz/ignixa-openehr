// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class BundleNamespaceTests
{
    private const string A = "https://a.example/fhir/";
    private const string B = "https://b.example/fhir/";
    private const string UpperHost = "https://A.EXAMPLE/fhir/";
    private const string Uuid = "urn:uuid:aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
    private const string UpperUuid = "URN:UUID:aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
    private const string MixedUuid = "Urn:Uuid:AAAAAAAA-aaaa-4aaa-8aaa-aaaaaaaaaaaa";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GivenTwoRestBases_WhenResolvingARelativeReference_ThenOnlyOmissionInTheReferringBaseRemovesIt(bool nested, bool referringToLive)
    {
        var source = Source("Patient/p");
        var sourceBase = referringToLive ? B : A;
        var (bundle, issues) = Assemble(nested, (sourceBase + "Observation/o", source),
            (A + "Patient/p", Patient(withhold: true)), (B + "Patient/p", Patient(withhold: false)));

        var entries = bundle["entry"]!.AsArray();
        entries.Count.ShouldBe(2);
        var observation = entries.Single(e => (string?)e!["resource"]!["resourceType"] == "Observation")!["resource"]!;
        observation.AsObject().ContainsKey("subject").ShouldBe(referringToLive);
        if (referringToLive)
        {
            ((string?)observation["subject"]!["display"]).ShouldBe("example");
        }

        issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference")
            .ShouldBe(referringToLive ? 0 : 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenASurvivingVersion_WhenAnotherVersionIsOmitted_ThenItsRelationshipSurvives(bool nested)
    {
        var (bundle, _) = Assemble(nested, (A + "Patient/p", Patient(withhold: true)), (A + "Observation/o", Source(A + "Patient/p")),
            (A + "Patient/p", Patient(withhold: false)));
        var observation = bundle["entry"]!.AsArray().Single(e => (string?)e!["resource"]!["resourceType"] == "Observation")!["resource"]!;
        ((string?)observation["subject"]?["reference"]).ShouldBe(A + "Patient/p");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAnAbsoluteReferenceInAnEmbeddedBundle_WhenAnOuterTargetIsLost_ThenAnInnerTargetTakesPrecedence(bool hasInnerTarget)
    {
        var members = new JsonArray(new JsonObject { ["fullUrl"] = B + "Observation/o", ["resource"] = Source(A + "Patient/p") });
        if (hasInnerTarget)
        {
            members.Add(new JsonObject { ["fullUrl"] = A + "Patient/p", ["resource"] = Patient(withhold: false) });
        }

        var parameters = new JsonObject
        {
            ["resourceType"] = "Parameters", ["id"] = "s", ["parameter"] = new JsonArray(new JsonObject
            {
                ["name"] = "data", ["resource"] = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = members },
            }),
        };
        var (bundle, issues) = Assemble(false, (A + "Parameters/s", parameters), (A + "Patient/p", Patient(withhold: true)));
        var observation = bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!["parameter"]![0]!["resource"]!["entry"]![0]!["resource"]!;
        observation.AsObject().ContainsKey("subject").ShouldBe(hasInnerTarget);
        issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath!.EndsWith("subject.reference", StringComparison.Ordinal))
            .ShouldBe(hasInnerTarget ? 0 : 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAnAbsoluteReferenceForwardedFromAnInnerBundle_WhenMatchingAnUnscopedOuterTarget_ThenTheReferringServiceBaseIsRetained(bool sameBase)
    {
        var inner = new JsonObject
        {
            ["resourceType"] = "Bundle", ["id"] = "inner", ["type"] = "collection",
            ["entry"] = new JsonArray(new JsonObject { ["fullUrl"] = (sameBase ? A : B) + "Observation/o", ["resource"] = Source(A + "Patient/p") }),
        };
        var (bundle, _) = Assemble(false, (A + "Bundle/inner", inner), ("urn:uuid:11111111-1111-1111-1111-111111111111", Patient(withhold: true)));
        var observation = bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!["entry"]![0]!["resource"]!.AsObject();
        observation.ContainsKey("subject").ShouldBe(!sameBase);
    }

    [Fact]
    public void GivenASurvivingVersionThatLaterLosesItsLabel_WhenTheLastTargetIsOmitted_ThenItsIncomingReferenceIsPruned()
    {
        var late = Patient(withhold: false);
        late["meta"]!["security"] = new JsonArray(Label("Observation/missing"));
        var (bundle, issues) = Assemble(false, (A + "Patient/p", Patient(withhold: true)), (A + "Observation/o", Source("Patient/p")),
            (A + "Patient/p", late), (A + "Observation/missing", JsonNode.Parse("""{"resourceType":"Observation","id":"missing","meta":{"versionId":false}}""")!.AsObject()));
        var only = bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!.AsObject();
        only.ContainsKey("subject").ShouldBeFalse();
        issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ShouldBe(1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GivenAnUnpublishedRestFullUrl_WhenResolvingARelativeReference_ThenItSuppliesNoServiceBase(bool nested, bool hasAdmittedBase)
    {
        List<(string, JsonObject)> input = [(B + "Observation/not-o", Source("Patient/p")), (A + "Patient/p", Patient(withhold: true))];
        if (hasAdmittedBase)
        {
            input.Add((A + "Patient/q", new JsonObject { ["resourceType"] = "Patient", ["id"] = "q" }));
        }

        var (bundle, issues) = Assemble(nested, [.. input]);
        var source = bundle["entry"]![0]!.AsObject();
        source.ContainsKey("fullUrl").ShouldBeFalse();
        source["resource"]!.AsObject().ContainsKey("subject").ShouldBeFalse();
        issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenADuplicateFullUrl_WhenOnlyTheFirstEntryPublishesIt_ThenOnlyThatEntryUsesItsServiceBase(bool nested)
    {
        var (bundle, _) = Assemble(nested, (A + "Observation/o", Source("Patient/p")), (A + "Observation/o", Source("Patient/p")),
            (A + "Patient/p", Patient(withhold: true)), (B + "Patient/p", Patient(withhold: false)));
        var entries = bundle["entry"]!.AsArray();
        ((string?)entries[0]!["fullUrl"]).ShouldBe(A + "Observation/o");
        entries[0]!["resource"]!.AsObject().ContainsKey("subject").ShouldBeFalse();
        entries[1]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
        ((string?)entries[1]!["resource"]!["subject"]?["reference"]).ShouldBe("Patient/p");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAMismatchedUrlClaim_WhenItsOwnerIsWithheldDuringPruning_ThenOnlyAnActualOmissionRetiresTheClaim(bool withhold)
    {
        var target = Patient(withhold: false);
        if (withhold)
        {
            target["meta"]!["security"] = new JsonArray(Label("urn:test:missing"));
        }

        var (bundle, _) = Assemble(false, (A + "Observation/o", Source(B + "Patient/wrong")),
            (B + "Patient/wrong", target), ("urn:test:missing", Patient(withhold: true)));
        bundle["entry"]![0]!["resource"]!.AsObject().ContainsKey("subject").ShouldBe(!withhold);
    }

    [Fact]
    public void GivenTwoAdmittedBases_WhenTheLastPublisherOfOneIsWithheld_ThenUnscopedEdgesUseTheRemainingBase()
    {
        var transient = Source("Patient/p");
        transient["meta"] = new JsonObject { ["security"] = new JsonArray(Label("urn:test:lost")) };
        var (bundle, _) = Assemble(false, ("urn:test:source", Source("Patient/p")), (B + "Observation/o", transient),
            (A + "Patient/q", new JsonObject { ["resourceType"] = "Patient", ["id"] = "q" }),
            (A + "Patient/p", Patient(withhold: true)), ("urn:test:live", Patient(withhold: false)),
            ("urn:test:lost", new JsonObject { ["resourceType"] = "Location", ["meta"] = new JsonObject { ["versionId"] = false } }));
        var entries = bundle["entry"]!.AsArray();
        entries.Count.ShouldBe(3);
        entries[0]!["resource"]!.AsObject().ContainsKey("subject").ShouldBeFalse();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void GivenAWithheldPatientWithAMismatchedRestClaim_WhenReferencingItsClaimedRelativeId_ThenOnlyTheClaimingBaseDropsTheReference(bool nested, bool sameBase)
    {
        const string Reference = "Patient/wrong";
        var (bundle, issues) = Assemble(nested, ((sameBase ? A : B) + "Observation/o", Source(Reference)), (A + Reference, Patient(withhold: true)));
        var observation = bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!.AsObject();
        var drops = issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ToList();
        if (sameBase)
        {
            observation.ContainsKey("subject").ShouldBeFalse();
            var drop = drops.ShouldHaveSingleItem();
            (drop.File, drop.Line, drop.Column).ShouldBe(("test.yml", 3, 5));
            drop.Message.ShouldNotContain(Reference);
            drop.Message.ShouldNotContain("example");
        }
        else
        {
            observation["subject"].ShouldBeJson("""{"reference":"Patient/wrong","display":"example"}""");
            drops.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(false, A + "Patient/p/_history/2", false)]
    [InlineData(true, A + "Patient/p/_history/2", false)]
    [InlineData(true, "Patient/p", false)]
    [InlineData(true, "urn:uuid:not-a-uuid", false)]
    [InlineData(true, "urn:oid:1.02.3", false)]
    [InlineData(true, "file:/example?query", false)]
    [InlineData(false, A + "Patient/p", true)]
    [InlineData(true, A + "Patient/p", true)]
    public void GivenAMemberFullUrl_WhenAdmittingAnIdentity_ThenOuterAndNestedBoundariesApplyTheSamePolicy(bool nested, string claim, bool valid)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient(withhold: false)));
        var member = bundle["entry"]!.AsArray().ShouldHaveSingleItem()!.AsObject();
        ((string?)member["fullUrl"]).ShouldBe(valid ? claim : null);
        if (valid)
        {
            issues.ShouldBeEmpty();
        }
        else
        {
            var issue = issues.ShouldHaveSingleItem();
            (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column)
                .ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl", "test.yml", 3, 5));
            issue.Message.ShouldNotContain(claim);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAWithheldMember_WhenCheckingAVersionedReference_ThenOnlyAnAdmittedWitnessPreservesIt(bool hasAdmittedIdentity)
    {
        const string Identity = A + "Patient/p";
        const string Reference = Identity + "/_history/3";
        var claim = hasAdmittedIdentity ? Identity : Identity + "/_history/2";
        // An empty outer entry is omitted without a label failure. A reference not resolved by
        // an admitted nested member must still reach that omission in the enclosing namespace.
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddInlineEntry("Patient", WriterSession.Origin, "p", Identity).ShouldNotBeNull();
        var source = new JsonObject { ["resourceType"] = "Observation", ["subject"] = new JsonObject { ["reference"] = Reference } };
        var supplied = new JsonObject
        {
            ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(
                new JsonObject { ["resource"] = source },
                new JsonObject { ["fullUrl"] = claim, ["resource"] = Patient(withhold: false) }),
        };
        builder.AddEntry(supplied, WriterSession.Origin);
        var members = builder.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!["entry"]!.AsArray();
        members.Count.ShouldBe(2);
        var subject = members[0]!["resource"]!["subject"];
        var drops = session.Issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ToList();
        if (hasAdmittedIdentity)
        {
            ((string?)subject?["reference"]).ShouldBe(Reference);
            drops.ShouldBeEmpty();
        }
        else
        {
            subject.ShouldBeNull();
            var drop = drops.ShouldHaveSingleItem();
            (drop.File, drop.Line, drop.Column).ShouldBe(("test.yml", 3, 5));
            drop.FhirPath.ShouldEndWith("subject.reference");
            drop.Message.ShouldNotContain(Identity);
            drop.Message.ShouldNotContain("example");
        }

        members[1]!.AsObject().ContainsKey("fullUrl").ShouldBe(hasAdmittedIdentity);
    }

    [Theory]
    [InlineData(false, Uuid, Uuid, true)]
    [InlineData(true, Uuid, Uuid, true)]
    [InlineData(false, Uuid, UpperUuid, false)]
    [InlineData(true, Uuid, UpperUuid, false)]
    [InlineData(false, Uuid, MixedUuid, true)]
    [InlineData(true, Uuid, MixedUuid, true)]
    [InlineData(false, A + "Patient/p", A + "Patient/p", true)]
    [InlineData(true, A + "Patient/p", A + "Patient/p", true)]
    [InlineData(false, A + "Patient/p", UpperHost + "Patient/p", false)]
    [InlineData(true, A + "Patient/p", UpperHost + "Patient/p", false)]
    [InlineData(false, A + "Patient/p", "https://a.EXAMPLE/fhir/Patient/p", true)]
    [InlineData(true, A + "Patient/p", "https://a.EXAMPLE/fhir/Patient/p", true)]
    public void GivenTwoSpellingsOfOneIdentity_WhenOnlyOneClaimIsWithheld_ThenAnExactClaimDecidesAndAnAmbiguousSpellingFailsClosed(
        bool nested, string withheldClaim, string reference, bool removed)
    {
        var survivingClaim = withheldClaim == Uuid ? UpperUuid : UpperHost + "Patient/p";
        var (bundle, issues) = Assemble(nested, (withheldClaim, Patient(withhold: true)), (survivingClaim, Patient(withhold: false)),
            (B + "Observation/o", Source(reference)));

        var entries = bundle["entry"]!.AsArray();
        entries.Count.ShouldBe(2);
        ((string?)entries[0]!["fullUrl"]).ShouldBe(survivingClaim);
        var observation = entries[1]!["resource"]!.AsObject();
        ((string?)observation["subject"]?["reference"]).ShouldBe(removed ? null : reference);
        var drops = issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ToList();
        if (removed)
        {
            var drop = drops.ShouldHaveSingleItem();
            (drop.File, drop.Line, drop.Column).ShouldBe(("test.yml", 3, 5));
            drop.Message.ShouldNotContain("example");
            drop.Message.ShouldNotContain("aaaa");
        }
        else
        {
            drops.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void GivenASingleClaimSpelledDifferently_WhenResolvingByItsNormalizedIdentity_ThenItsOwnFateDecides(bool nested, bool withhold)
    {
        var (bundle, issues) = Assemble(nested, (UpperUuid, Patient(withhold)), (B + "Observation/o", Source(Uuid)));

        var observation = bundle["entry"]!.AsArray().Last()!["resource"]!.AsObject();
        ((string?)observation["subject"]?["reference"]).ShouldBe(withhold ? null : Uuid);
        issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ShouldBe(withhold ? 1 : 0);
    }

    [Theory]
    [InlineData("outcome-only", "Bundle.entry.response.outcome.entry.resource.subject.reference")]
    [InlineData("outcome-with-resource", "Bundle.entry.response.outcome.entry.resource.subject.reference")]
    [InlineData("parameters", "Bundle.entry.resource.parameter.resource.entry.resource.subject.reference")]
    public void GivenAnInnerBundleReferencingAWithheldOuterEntry_WhenItIsHeldByAnyWrapper_ThenTheReferenceIsDropped(string holder, string path)
    {
        const string Target = A + "Patient/w1";
        var inner = JsonNode.Parse("""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":
              {"resourceType":"Observation","id":"o","status":"final","code":{"text":"t"},"subject":{"reference":"https://a.example/fhir/Patient/w1"}}}]}
            """)!.AsObject();
        var wrapper = holder switch
        {
            "outcome-only" => new JsonObject { ["response"] = new JsonObject { ["status"] = "200", ["outcome"] = inner } },
            "outcome-with-resource" => new JsonObject
            {
                ["resource"] = new JsonObject { ["resourceType"] = "Patient", ["id"] = "q" },
                ["response"] = new JsonObject { ["status"] = "200", ["outcome"] = inner },
            },
            _ => new JsonObject
            {
                ["resource"] = new JsonObject
                {
                    ["resourceType"] = "Parameters", ["parameter"] = new JsonArray(new JsonObject { ["name"] = "data", ["resource"] = inner }),
                },
            },
        };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddInlineEntry("Patient", WriterSession.Origin, "w1", Target).ShouldNotBeNull(); // Empty, so withheld.
        builder.AddEntry(new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(wrapper) }, WriterSession.Origin);

        var member = builder.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!["entry"]!.AsArray().ShouldHaveSingleItem()!;
        var held = holder == "parameters" ? member["resource"]!["parameter"]![0]!["resource"]! : member["response"]!["outcome"]!;
        var observation = held["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!.AsObject();
        observation.ContainsKey("subject").ShouldBeFalse();
        ((string?)observation["code"]!["text"]).ShouldBe("t");
        var drop = session.Issues.ShouldHaveSingleItem();
        (drop.Code, drop.FhirPath, drop.File, drop.Line, drop.Column)
            .ShouldBe((FhirConnectIssueCodes.UnresolvedReference, path, "test.yml", 3, 5));
        drop.Message.ShouldNotContain("example");
    }

    // F55 F-k: a nested Bundle is its own namespace. Its withheld member's identity never becomes an outer target or
    // tombstone, so an unrelated outer same-URL Reference survives; inside, that withheld claim decides before any outer
    // entry is consulted.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAWithheldMemberOfANestedBundle_WhenEachNamespaceReferencesItsUrl_ThenOnlyTheNestedReferenceIsDropped(bool outerTargetLive)
    {
        const string Target = A + "Patient/p";
        var inner = new JsonObject
        {
            ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(
                new JsonObject { ["fullUrl"] = Target, ["resource"] = Patient(withhold: true) },
                new JsonObject { ["fullUrl"] = A + "Observation/o", ["resource"] = Source(Target) }),
        };
        inner["id"] = "b";
        List<(string, JsonObject)> input = [(A + "Bundle/b", inner), (A + "Observation/o", Source(Target))];
        if (outerTargetLive)
        {
            input.Add((Target, Patient(withhold: false)));
        }

        var (bundle, issues) = Assemble(false, [.. input]);

        var entries = bundle["entry"]!.AsArray();
        entries.Count.ShouldBe(outerTargetLive ? 3 : 2);
        var innerMembers = entries[0]!["resource"]!["entry"]!.AsArray();
        ((string?)innerMembers.ShouldHaveSingleItem()!["fullUrl"]).ShouldBe(A + "Observation/o");
        innerMembers[0]!["resource"]!.AsObject().ContainsKey("subject").ShouldBeFalse();
        ((string?)entries[1]!["resource"]!["subject"]!["reference"]).ShouldBe(Target);
        issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ShouldBe(1);
    }

    // Toolkit lead e3: R4 lets a bare '#' in a contained resource name its container. Entry wrapper metadata of a
    // contained Bundle is inside that contained resource; a Bundle that is not contained gives '#' no target.
    [Theory]
    [InlineData("contained", true)]
    [InlineData("top-level", false)]
    [InlineData("embedded", false)]
    public void GivenABareFragmentInBundleEntryMetadata_WhenTheBundleIsOrIsNotContained_ThenOnlyAContainedOneKeepsIt(string position, bool kept)
    {
        const string Wrapper = """{"extension":[{"url":"urn:test","valueReference":{"reference":"#"}}],"resource":{"resourceType":"Patient","active":true}}""";
        const string Inner = """{"resourceType":"Bundle","id":"b","type":"collection","entry":[""" + Wrapper + "]}";
        var resource = position switch
        {
            "contained" => """{"resourceType":"Observation","status":"final","focus":[{"reference":"#b"}],"contained":[""" + Inner + "]}",
            "top-level" => Inner,
            _ => """{"resourceType":"Parameters","parameter":[{"name":"data","resource":""" + Inner + "}]}",
        };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(JsonNode.Parse(resource)!.AsObject(), WriterSession.Origin);

        var published = builder.Build()["entry"]![0]!["resource"]!.ToJsonString();
        published.Contains("\"reference\":\"#\"", StringComparison.Ordinal).ShouldBe(kept);
        published.ShouldContain("\"active\":true");
        session.Issues.Count.ShouldBe(kept ? 0 : 1);
    }

    private static JsonObject Source(string reference) => new()
    {
        ["resourceType"] = "Observation", ["id"] = "o", ["status"] = "final",
        ["subject"] = new JsonObject { ["reference"] = reference, ["display"] = "example" },
    };

    private static JsonObject Label(string reference) => new()
    {
        ["extension"] = new JsonArray(new JsonObject { ["url"] = "urn:test", ["valueReference"] = new JsonObject { ["reference"] = reference } }),
    };

    private static JsonObject Patient(bool withhold)
    {
        var meta = new JsonObject { ["versionId"] = withhold ? "1" : "2" };
        if (withhold)
        {
            meta["security"] = new JsonArray(Label("#missing"));
        }

        return new JsonObject { ["resourceType"] = "Patient", ["id"] = "p", ["meta"] = meta, ["active"] = true };
    }

    private static (JsonObject Bundle, List<FhirConnectIssue> Issues) Assemble(bool nested, params (string Url, JsonObject Resource)[] input)
    {
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        if (nested)
        {
            var entries = new JsonArray();
            foreach (var (url, resource) in input)
            {
                entries.Add(new JsonObject { ["fullUrl"] = url, ["resource"] = resource });
            }

            builder.AddEntry(new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = entries }, WriterSession.Origin);
        }
        else
        {
            foreach (var (url, resource) in input)
            {
                builder.AddEntry(resource, WriterSession.Origin, fullUrl: url);
            }
        }

        var result = builder.Build();
        return (nested ? result["entry"]![0]!["resource"]!.AsObject() : result, session.Issues);
    }
}
