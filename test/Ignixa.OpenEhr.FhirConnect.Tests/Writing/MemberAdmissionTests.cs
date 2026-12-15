// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class MemberAdmissionTests
{
    private const string Target = "urn:test:member";

    public static TheoryData<string, string, bool> EntryCases()
    {
        var cases = new TheoryData<string, string, bool>();
        foreach (var route in new[] { "outer", "bundle", "contained-bundle", "embedded-bundle" })
        {
            foreach (var input in new[] { "absent", "absent-id", "valid", "metadata-only", "bad-url", "versioned-url", "no-url", "bad-id", "null-id", "bad-_id", "duplicate-id",
                "null-meta", "array-meta", "number-version", "null-version", "space-version", "duplicate-version", "bad-_version",
                "null-updated", "offsetless-updated", "bad-date", "bad-_updated", "no-url-bad-version" })
            {
                cases.Add(route, input, input is "absent" or "absent-id" or "valid" or "metadata-only" or "bad-url" or "versioned-url" or "no-url");
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(EntryCases))]
    public void GivenIdenticalMemberMetadata_WhenAssemblingByDifferentRoutes_ThenAdmissionAndReferenceOutcomesAgree(string route, string input, bool keep)
    {
        var member = Patient(input);
        const string Rest = "https://example.test/fhir/Patient/p";
        var target = input == "versioned-url" ? Rest : Target;
        var url = input switch { "bad-url" => "not a URL", "versioned-url" => Rest + "/_history/1", "no-url" or "no-url-bad-version" => null, _ => Target };
        var reference = input == "versioned-url" ? Rest : url == Target ? Target : "Patient/p";
        var preservesReference = keep && input != "versioned-url";
        var source = new JsonObject { ["resourceType"] = "Observation", ["subject"] = new JsonObject { ["reference"] = reference } };
        var omitted = JsonNode.Parse("""{"resourceType":"Patient","id":"p","meta":{"security":[{}]}}""")!.AsObject();
        var issues = new List<FhirConnectIssue>();
        var builder = new FhirBundleBuilder(issues);
        if (route == "outer")
        {
            builder.AddEntry(source, WriterSession.Origin);
            builder.AddEntry(omitted, WriterSession.Origin, fullUrl: target);
            builder.AddEntry(member, WriterSession.Origin, fullUrl: url);
        }
        else
        {
            var candidate = new JsonObject { ["resource"] = member };
            if (url is not null)
            {
                candidate["fullUrl"] = url;
            }

            var inner = new JsonObject
            {
                ["resourceType"] = "Bundle", ["id"] = "inner", ["type"] = "collection",
                ["entry"] = new JsonArray(new JsonObject { ["resource"] = source },
                    new JsonObject { ["fullUrl"] = target, ["resource"] = omitted }, candidate),
            };
            builder.AddEntry(Wrap(route, inner), WriterSession.Origin);
        }

        var result = builder.Build();
        var bundle = route == "outer" ? result : Unwrap(route, result["entry"].ShouldNotBeNull().AsArray().ShouldHaveSingleItem()!["resource"]!);
        var entries = bundle["entry"].ShouldNotBeNull().AsArray();
        entries.Count.ShouldBe(keep ? 2 : 1);
        var subject = entries[0]!["resource"]!["subject"];
        if (preservesReference)
        {
            ((string?)subject?["reference"]).ShouldBe(reference);
        }
        else
        {
            subject.ShouldBeNull();
        }
        if (keep)
        {
            ((string?)entries[1]!["fullUrl"]).ShouldBe(input is "bad-url" or "versioned-url" ? null : url);
        }

        if (!preservesReference)
        {
            var drop = issues.Single(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
            (drop.File, drop.Line, drop.Column, drop.FhirPath).ShouldBe(("test.yml", 3, 5, "Observation.subject.reference"));
            drop.Message.ShouldNotContain(reference);
        }
    }

    [Theory]
    [InlineData("null", true)]
    [InlineData("42", true)]
    [InlineData("""{"id":"mark"}""", false)]
    [InlineData("[]", false)]
    public void GivenANestedWrapper_WhenAnIdentityFieldIsNotText_ThenMalformedAndMissingAreDistinct(string json, bool fullUrl)
    {
        var wrapper = new JsonObject { ["resource"] = Patient("absent"), [fullUrl ? "fullUrl" : "_fullUrl"] = JsonNode.Parse(json) };
        var bundle = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(wrapper) };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(bundle, WriterSession.Origin);
        var output = builder.Build()["entry"]![0]!["resource"]!;
        if (fullUrl)
        {
            output["entry"]![0]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
            session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
        }
        else if (json == "[]")
        {
            output.AsObject().ContainsKey("entry").ShouldBeFalse();
            session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        }
        else
        {
            ((string?)output["entry"]![0]!["_fullUrl"]!["id"]).ShouldBe("mark");
            session.Issues.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenMalformedWrapperMetadata_WhenAdmittingMembers_ThenTheUnrelatedSiblingSurvives(bool hasResource)
    {
        var wrapper = new JsonObject { ["_fullUrl"] = JsonNode.Parse("""{"id":"a","id":"b"}""") };
        if (hasResource)
        {
            wrapper["resource"] = Patient("absent");
        }

        var sibling = new JsonObject { ["resourceType"] = "Patient", ["id"] = "q" };
        var inner = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection",
            ["entry"] = new JsonArray(wrapper, new JsonObject { ["resource"] = sibling }) };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(inner, WriterSession.Origin);
        var result = builder.Build()["entry"].ShouldNotBeNull().AsArray().ShouldHaveSingleItem()!["resource"]!;
        result["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"].ShouldBeJson(sibling.ToJsonString());
        session.SingleIssue().FhirPath.ShouldBe("Bundle.entry.fullUrl");
    }

    // Bundle.entry is a publication boundary like contained and extension: a singleton object or a non-object item in
    // place of the array of wrappers withholds the owner, so a withheld member can never be left behind in it.
    [Theory]
    [InlineData("top-level", """{"resource":{"resourceType":"Patient","active":true,"meta":{"security":[{}]}}}""")]
    [InlineData("contained", """{"resource":{"resourceType":"Patient","active":true,"meta":{"security":[{}]}}}""")]
    [InlineData("top-level", """{"resource":{"resourceType":"Patient","active":true}}""")]
    [InlineData("top-level", """[{"resource":{"resourceType":"Patient","active":true}},"not a wrapper"]""")]
    public void GivenABundleEntryThatIsNotAnArrayOfWrappers_WhenBuilding_ThenNoPartOfItsOwnerIsPublished(string position, string entry)
    {
        var inner = $$"""{"resourceType":"Bundle","id":"b","type":"collection","entry":{{entry}}}""";
        var owner = position == "contained"
            ? $$"""{"resourceType":"Observation","status":"final","focus":[{"reference":"#b"}],"contained":[{{inner}}]}"""
            : inner;
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(JsonNode.Parse(owner)!.AsObject(), WriterSession.Origin);
        builder.AddEntry(new JsonObject { ["resourceType"] = "Device", ["status"] = "active" }, WriterSession.Origin);

        var published = builder.Build();

        published.ToJsonString().ShouldNotContain("Patient");
        published["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"].ShouldBeJson("""{"resourceType":"Device","status":"active"}""");
        session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.FhirSchema && i.FhirPath == "Bundle.entry");
    }

    // Toolkit lead e2: the issue says the entry gets no fullUrl, so a wrapper without a resource (a batch-response
    // entry) must not publish it either. A valid fullUrl there is kept; it is not an identity.
    [Theory]
    [InlineData("\"not a uri\"", false)]
    [InlineData("\"https://a.example/fhir/Patient/p/_history/1\"", false)]
    [InlineData("17", false)]
    [InlineData("\"https://a.example/fhir/Patient/p\"", true)]
    public void GivenAWrapperWithoutAResource_WhenItsFullUrlIsInvalid_ThenTheFullUrlAndItsMetadataAreNotPublished(string fullUrl, bool valid)
    {
        var inner = JsonNode.Parse($$$"""
            {"resourceType":"Bundle","type":"batch-response","entry":[
              {"fullUrl":{{{fullUrl}}},"_fullUrl":{"id":"mark"},"response":{"status":"200"}},
              {"resource":{"resourceType":"Patient","id":"q"},"response":{"status":"201"}}]}
            """)!.AsObject();
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(inner, WriterSession.Origin);

        var wrappers = builder.Build()["entry"]![0]!["resource"]!["entry"]!.AsArray();
        wrappers.Count.ShouldBe(2);
        var wrapper = wrappers[0]!.AsObject();
        wrapper.ContainsKey("fullUrl").ShouldBe(valid);
        wrapper.ContainsKey("_fullUrl").ShouldBe(valid);
        wrapper["response"].ShouldBeJson("""{"status":"200"}""");
        session.Issues.Count.ShouldBe(valid ? 0 : 1);
    }

    // Toolkit lead e1: a resource-less wrapper with malformed _fullUrl is omitted; it has no resource, so its URL
    // never becomes a cleanup identity that could remove an unrelated reference. Duplicate members are no different:
    // only a wrapper that could hold an entry resource has claims to retire.
    [Theory]
    [InlineData("""{"extension":[{}]}""", false, false)]
    [InlineData("""{"id":"a"},"_fullUrl":{"id":"b"}""", false, false)]
    [InlineData("""{"id":"a"},"_fullUrl":{"id":"b"}""", true, true)]
    public void GivenAWrapperWithMalformedFullUrlMetadata_WhenOmitted_ThenOnlyAResourceBearingOneRetiresItsUrl(string metadata, bool hasResource, bool retired)
    {
        const string Url = "urn:oid:1.2.3";
        var resource = hasResource ? ""","resource":{"resourceType":"Patient","id":"p"}""" : string.Empty;
        var inner = JsonNode.Parse($$$$"""
            {"resourceType":"Bundle","type":"batch-response","entry":[
              {"fullUrl":"{{{{Url}}}}","_fullUrl":{{{{metadata}}}},"response":{"status":"200"}{{{{resource}}}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"{{{{Url}}}}"}}}]}
            """)!.AsObject();
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(inner, WriterSession.Origin);

        var survivor = builder.Build()["entry"]![0]!["resource"]!["entry"]!.AsArray().ShouldHaveSingleItem()!;
        survivor["resource"]!.AsObject().ContainsKey("subject").ShouldBe(!retired);
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(retired ? 1 : 0);
    }

    [Theory]
    [InlineData("_id")]
    [InlineData("_versionId")]
    [InlineData("_lastUpdated")]
    [InlineData("_fullUrl")]
    [InlineData("_id", true)]
    public void GivenAnEmptyExtensionArray_WhenCheckingIdentityMetadata_ThenItCannotAdmitTheMember(string key, bool hasElementId = false)
    {
        var member = Patient("absent");
        var wrapper = new JsonObject { ["resource"] = member };
        var metadata = new JsonObject { ["extension"] = new JsonArray() };
        if (hasElementId)
        {
            metadata["id"] = "marker";
        }
        if (key == "_fullUrl")
        {
            wrapper[key] = metadata;
        }
        else if (key == "_id")
        {
            member[key] = metadata;
        }
        else
        {
            member["meta"] = new JsonObject { [key] = metadata };
        }

        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(wrapper) }, WriterSession.Origin);
        builder.Build()["entry"]![0]!["resource"]!.AsObject().ContainsKey("entry").ShouldBeFalse();
        session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    public static TheoryData<bool, string, bool> ChildCases()
    {
        var cases = new TheoryData<bool, string, bool>();
        foreach (var contained in new[] { true, false })
        {
            foreach (var input in new[] { "absent", "valid", "metadata-only", "absent-id", "bad-id", "null-id", "bad-_id", "duplicate-id",
                "missing-type", "unknown-type", "null-meta", "array-meta", "number-version", "null-version", "space-version",
                "duplicate-version", "bad-_version", "null-updated", "offsetless-updated", "bad-date", "bad-_updated" })
            {
                var ordinary = input is "absent" or "valid" or "metadata-only" or "absent-id";
                var dom4 = input is "number-version" or "null-version" or "space-version" or "duplicate-version" or "bad-_version"
                    or "null-updated" or "offsetless-updated" or "bad-date" or "bad-_updated";
                cases.Add(contained, input, ordinary || (contained && dom4));
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(ChildCases))]
    public void GivenADirectResourceChild_WhenAdmittingItsOwner_ThenOnlyAnEligibleOwnerCanPreserveAReference(bool contained, string input, bool keep)
    {
        var child = Patient(input);
        var owner = contained
            ? new JsonObject { ["resourceType"] = "Observation", ["contained"] = new JsonArray(child), ["status"] = "final" }
            : Wrap("embedded-bundle", child);
        var source = new JsonObject { ["resourceType"] = "Observation", ["focus"] = new JsonArray(new JsonObject { ["reference"] = Target }) };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(source, WriterSession.Origin);
        builder.AddEntry(owner, WriterSession.Origin, fullUrl: Target);
        var entries = builder.Build()["entry"]!.AsArray();
        entries.Count.ShouldBe(keep ? 2 : 1);
        entries[0]!["resource"]!.AsObject().ContainsKey("focus").ShouldBe(keep);
        if (keep && contained && input is not ("absent" or "absent-id"))
        {
            var emitted = entries[1]!["resource"]!["contained"]![0]!.AsObject();
            emitted.ContainsKey("meta").ShouldBeFalse();
            var omissions = session.Issues.Where(i => i.Code == FhirConnectIssueCodes.FhirSchema).ToList();
            omissions.Count.ShouldBe(input == "valid" ? 2 : 1);
            omissions.ShouldAllBe(i => i.File == "test.yml" && i.Line == 3 && i.Column == 5
                && (i.FhirPath == "Patient.meta.versionId" || i.FhirPath == "Patient.meta.lastUpdated"));
        }
        else if (!keep)
        {
            session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.focus.reference");
        }
    }

    [Theory]
    [InlineData(true, "null")]
    [InlineData(true, "42")]
    [InlineData(true, "[null]")]
    [InlineData(true, """{"resourceType":"Patient"}""")]
    [InlineData(false, "null")]
    [InlineData(false, "42")]
    [InlineData(false, """[{"resourceType":"Patient"}]""")]
    public void GivenAMalformedResourceSlot_WhenAdmittingItsOwner_ThenItIsNotTreatedAsAnAbsentChild(bool contained, string json)
    {
        var value = JsonNode.Parse(json);
        var owner = contained ? new JsonObject { ["resourceType"] = "Observation", ["contained"] = value }
            : new JsonObject { ["resourceType"] = "Parameters", ["parameter"] = new JsonArray(new JsonObject { ["name"] = "data", ["resource"] = value }) };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(owner, WriterSession.Origin);
        builder.Build().ContainsKey("entry").ShouldBeFalse();
        session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAmbiguousWrapperOrResourceIdentity_WhenReadingClaims_ThenOnlyThatMemberIsOmittedAndEachAliasIsRetired(bool wrapperDuplicate)
    {
        var ambiguous = JsonNode.Parse(wrapperDuplicate
            ? """{"fullUrl":"urn:test:first","fullUrl":"urn:test:second","resource":{"resourceType":"Patient","id":"p"}}"""
            : """{"resource":{"resourceType":"Patient","id":"one","id":"two"}}""")!;
        var aliases = wrapperDuplicate ? new[] { "urn:test:first", "urn:test:second" } : ["Patient/one", "Patient/two"];
        var observation = new JsonObject
        {
            ["resourceType"] = "Observation", ["status"] = "final",
            ["focus"] = new JsonArray([.. aliases.Select(text => new JsonObject { ["reference"] = text })]),
        };
        var inner = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(ambiguous, new JsonObject { ["resource"] = observation }) };
        var session = new WriterSession();
        var builder = new FhirBundleBuilder(session.Issues);
        builder.AddEntry(inner, WriterSession.Origin);
        var wrapper = builder.Build()["entry"].ShouldNotBeNull().AsArray().ShouldHaveSingleItem();
        var surviving = wrapper!["resource"]!["entry"].ShouldNotBeNull().AsArray().ShouldHaveSingleItem()!["resource"]!;
        surviving.AsObject().ContainsKey("focus").ShouldBeFalse();
        session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(2);
    }

    private static JsonObject Patient(string input)
    {
        if (input == "duplicate-id")
        {
            return JsonNode.Parse("""{"resourceType":"Patient","id":"p","id":"q","active":true}""")!.AsObject();
        }

        var member = new JsonObject { ["resourceType"] = "Patient", ["id"] = "p", ["active"] = true };
        switch (input)
        {
            case "bad-id": member["id"] = "bad id"; break;
            case "absent-id": member.Remove("id"); break;
            case "missing-type": member.Remove("resourceType"); break;
            case "unknown-type": member["resourceType"] = "Unknown"; break;
            case "null-id": member["id"] = null; break;
            case "bad-_id": member["_id"] = new JsonArray(); break;
            case "null-meta": member["meta"] = null; break;
            case "array-meta": member["meta"] = new JsonArray(); break;
            case "absent": case "bad-url": case "versioned-url": case "no-url": break;
            default:
                member["meta"] = JsonNode.Parse(input switch
                {
                    "valid" => """{"versionId":"v1","lastUpdated":"2024-02-29T01:00:00Z"}""",
                    "metadata-only" => """{"_versionId":{"id":"marker"}}""",
                    "number-version" or "no-url-bad-version" => """{"versionId":1}""",
                    "null-version" => """{"versionId":null}""",
                    "space-version" => """{"versionId":"bad version"}""",
                    "duplicate-version" => """{"versionId":"one","versionId":"two"}""",
                    "bad-_version" => """{"_versionId":false}""",
                    "null-updated" => """{"lastUpdated":null}""",
                    "offsetless-updated" => """{"lastUpdated":"2024-02-29T01:00:00"}""",
                    "bad-date" => """{"lastUpdated":"2024-02-30T01:00:00Z"}""",
                    "bad-_updated" => """{"_lastUpdated":[]}""",
                    _ => throw new ArgumentOutOfRangeException(nameof(input)),
                });
                break;
        }

        return member;
    }

    private static JsonObject Wrap(string route, JsonObject child) => route switch
    {
        "bundle" => child,
        "contained-bundle" => new JsonObject { ["resourceType"] = "Observation", ["contained"] = new JsonArray(child), ["focus"] = new JsonArray(new JsonObject { ["reference"] = "#inner" }) },
        "embedded-bundle" => new JsonObject { ["resourceType"] = "Parameters", ["parameter"] = new JsonArray(new JsonObject { ["name"] = "data", ["resource"] = child }) },
        _ => throw new ArgumentOutOfRangeException(nameof(route)),
    };

    private static JsonNode Unwrap(string route, JsonNode resource) => route switch
    {
        "bundle" => resource,
        "contained-bundle" => resource["contained"]![0]!,
        "embedded-bundle" => resource["parameter"]![0]!["resource"]!,
        _ => throw new ArgumentOutOfRangeException(nameof(route)),
    };
}
