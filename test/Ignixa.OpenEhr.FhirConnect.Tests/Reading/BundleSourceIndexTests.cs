// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// Reference resolution between the resources of one source (design §2): <c>#id</c> in the originating container,
/// an entry's fullUrl by its canonical identity (the writer's UriIdentity and BundleFullUrl rules), a relative
/// <c>Type/id</c> in the origin's REST base and then among entries without a base, and a version-specific reference
/// against <c>meta.versionId</c>. Anything not exactly one admitted resource of an allowed type is unresolved, positioned
/// and value-free, and only that branch is skipped.
/// </summary>
public class BundleSourceIndexTests
{
    [Fact]
    public void GivenContainedResources_WhenResolvingLocalReferences_ThenEachIsScopedToItsContainer()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"o1","status":"final",
                 "contained":[{"resourceType":"Patient","id":"p"},
                              {"resourceType":"Specimen","id":"s","subject":{"reference":"#p"},"parent":[{"reference":"#"}]}],
                 "subject":{"reference":"#p"},"specimen":{"reference":"#s"}}},
              {"resource":{"resourceType":"Observation","id":"o2","status":"final","contained":[{"resourceType":"Patient","id":"q"}],
                 "specimen":{"reference":"#s"},"focus":[{"reference":"#q"},{"reference":"#"}]}}]}
            """);
        var (first, second) = (source.Entries[0], source.Entries[1]);

        Resolve(source, first, "subject").ShouldBeSameAs(first.Contained[0]);
        Resolve(source, first, "specimen").ShouldBeSameAs(first.Contained[1]);
        Resolve(source, first.Contained[1], "subject").ShouldBeSameAs(first.Contained[0]); // A sibling in the same container.
        Resolve(source, second, "focus").ShouldBeSameAs(second.Contained[0]);
        source.Issues.ShouldBeEmpty();

        Resolve(source, second, "specimen").ShouldBeNull(); // Another entry's contained resource is out of scope.
        Resolve(source, second, "focus", 1).ShouldBeNull(); // A bare # outside a contained resource has no target.
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.specimen"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.focus[1]"),
        ]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenABareHashInAContainedResource_WhenResolved_ThenItIsTheContainerAndFollowingItBackIsACycle()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Observation","id":"o","status":"final",
             "contained":[{"resourceType":"Observation","id":"c","status":"final","focus":[{"reference":"#"}]}],"hasMember":[{"reference":"#c"}]}
            """);
        var observation = source.Entries[0];

        Resolve(source, observation.Contained[0], "focus").ShouldBeSameAs(observation);
        source.Select("hasMember.resolve().focus.resolve()", observation.Element).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, "Observation.contained[0].focus[0]")]);
    }

    [Theory]
    [InlineData("urn:uuid:6e1d6f8c-5d1a-4c0e-9f3e-1a2b3c4d5e6f")]
    [InlineData("URN:UUID:6E1D6F8C-5D1A-4C0E-9F3E-1A2B3C4D5E6F")]
    [InlineData("urn:uuid:6E1D6F8C-5D1A-4C0E-9F3E-1A2B3C4D5E6F")]
    public void GivenAUuidFullUrl_WhenAnySpellingOfItIsReferenced_ThenItResolvesByItsCanonicalIdentity(string reference)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:6e1d6f8c-5d1a-4c0e-9f3e-1a2b3c4d5e6f","resource":{"resourceType":"Patient"}},
              {"fullUrl":"urn:uuid:0a0b0c0d-0e0f-4a1b-8c2d-3e4f5a6b7c8d","resource":{"resourceType":"Observation","status":"final","subject":{"reference":"{{{{reference}}}}"}}}]}
            """);

        Resolve(source, source.Entries[1], "subject").ShouldBeSameAs(source.Entries[0]);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("HTTPS://Example.ORG:443/fhir/Patient/p", true)]
    [InlineData("https://example.org/fhir/./x/../Patient/p", true)]
    [InlineData("https://example.org/fhir/patient/p", false)]
    [InlineData("https://example.org/FHIR/Patient/p", false)]
    public void GivenAnHttpFullUrl_WhenReferencedAbsolutely_ThenOnlyAnEquivalentSpellingResolves(string reference, bool resolves)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://example.org/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"{{{{reference}}}}"}}}]}
            """);

        (Resolve(source, source.Entries[1], "subject") is not null).ShouldBe(resolves);
    }

    [Fact]
    public void GivenTwoEntriesClaimingOneCanonicalFullUrl_WhenEitherSpellingIsReferenced_ThenItIsAmbiguous()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:6e1d6f8c-5d1a-4c0e-9f3e-1a2b3c4d5e6f","resource":{"resourceType":"Patient","id":"a"}},
              {"fullUrl":"URN:UUID:6e1d6f8c-5d1a-4c0e-9f3e-1a2b3c4d5e6f","resource":{"resourceType":"Patient","id":"b"}},
              {"resource":{"resourceType":"Observation","status":"final",
                "subject":{"reference":"urn:uuid:6e1d6f8c-5d1a-4c0e-9f3e-1a2b3c4d5e6f"},
                "focus":[{"reference":"URN:UUID:6E1D6F8C-5D1A-4C0E-9F3E-1A2B3C4D5E6F"}]}}]}
            """);
        var observation = source.Entries[2];

        Resolve(source, observation, "subject").ShouldBeNull();
        Resolve(source, observation, "focus").ShouldBeNull();
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.subject"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[0]"),
        ]);
    }

    [Fact]
    public void GivenAnOidFullUrl_WhenReferencedInAnotherCase_ThenItResolves()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:oid:1.2.3.4","resource":{"resourceType":"Patient"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"URN:OID:1.2.3.4"}}}]}
            """);

        Resolve(source, source.Entries[1], "subject").ShouldBeSameAs(source.Entries[0]);
    }

    [Fact]
    public void GivenRelativeReferences_WhenResolved_ThenTheOriginsRestBaseComesBeforeEntriesWithoutABase()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://a.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","active":true}},
              {"fullUrl":"https://b.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","active":false}},
              {"resource":{"resourceType":"Patient","id":"q"}},
              {"fullUrl":"https://b.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final",
                 "focus":[{"reference":"Patient/p"},{"reference":"Patient/q"},{"reference":"https://b.example/fhir/Patient/q"}]}},
              {"fullUrl":"urn:uuid:0a0b0c0d-0e0f-4a1b-8c2d-3e4f5a6b7c8d","resource":{"resourceType":"Observation","status":"final",
                 "focus":[{"reference":"Patient/q"},{"reference":"Patient/p"}]}}]}
            """);
        var (restful, unbased) = (source.Entries[3], source.Entries[4]);

        Resolve(source, restful, "focus", 0).ShouldBeSameAs(source.Entries[1]); // Its own base, not the same id at another one.
        Resolve(source, restful, "focus", 1).ShouldBeSameAs(source.Entries[2]); // No entry at its base; a unique entry without one.
        Resolve(source, restful, "focus", 2).ShouldBeSameAs(source.Entries[2]); // Its own base spelled out absolutely.
        Resolve(source, unbased, "focus", 0).ShouldBeSameAs(source.Entries[2]);
        source.Issues.ShouldBeEmpty();

        Resolve(source, unbased, "focus", 1).ShouldBeNull(); // Patient/p is at two bases, none of them this entry's.
        source.Codes().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[4].resource.focus[1]")]);
    }

    [Fact]
    public void GivenTwoEntriesWithoutABaseSharingATypeAndId_WhenReferenced_ThenItIsAmbiguous()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"fullUrl":"urn:uuid:0a0b0c0d-0e0f-4a1b-8c2d-3e4f5a6b7c8d","resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"}}}]}
            """);

        Resolve(source, source.Entries[2], "subject").ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.subject")]);
    }

    [Fact]
    public void GivenVersionSpecificReferences_WhenResolved_ThenOnlyTheMatchingMetaVersionIdIsTheTarget()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://a.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"}}},
              {"fullUrl":"https://a.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"2"}}},
              {"fullUrl":"https://a.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final",
                 "subject":{"reference":"Patient/p/_history/2"},
                 "focus":[{"reference":"https://a.example/fhir/Patient/p/_history/1"},{"reference":"Patient/p/_history/3"},{"reference":"Patient/p"}]}}]}
            """);
        var observation = source.Entries[2];

        Resolve(source, observation, "subject").ShouldBeSameAs(source.Entries[1]);
        Resolve(source, observation, "focus", 0).ShouldBeSameAs(source.Entries[0]);
        source.Issues.ShouldBeEmpty();

        Resolve(source, observation, "focus", 1).ShouldBeNull(); // No such version.
        Resolve(source, observation, "focus", 2).ShouldBeNull(); // Two versions: which one is meant is unknown.
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[1]"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[2]"),
        ]);
    }

    [Fact]
    public void GivenATargetOfATypeTheReferenceDoesNotAllow_WhenResolved_ThenItIsUnresolved()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"urn:uuid:6e1d6f8c-5d1a-4c0e-9f3e-1a2b3c4d5e6f","resource":{"resourceType":"Observation","status":"final"}},
              {"fullUrl":"urn:uuid:0a0b0c0d-0e0f-4a1b-8c2d-3e4f5a6b7c8d","resource":{"resourceType":"Patient"}},
              {"resource":{"resourceType":"Observation","status":"final",
                "subject":{"reference":"urn:uuid:6e1d6f8c-5d1a-4c0e-9f3e-1a2b3c4d5e6f"},
                "focus":[{"reference":"urn:uuid:0a0b0c0d-0e0f-4a1b-8c2d-3e4f5a6b7c8d","type":"Group"},
                         {"reference":"urn:uuid:0a0b0c0d-0e0f-4a1b-8c2d-3e4f5a6b7c8d","type":"http://hl7.org/fhir/StructureDefinition/Patient"}]}}]}
            """);
        var observation = source.Entries[2];

        Resolve(source, observation, "subject").ShouldBeNull(); // Observation.subject allows Patient, Group, Device and Location.
        Resolve(source, observation, "focus", 0).ShouldBeNull(); // Reference.type says Group.
        Resolve(source, observation, "focus", 1).ShouldBeSameAs(source.Entries[1]);
        Resolve(source, observation, "focus", 1, expectedType: "Group").ShouldBeNull(); // The mapping expects another type.
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.subject"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[0]"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[1]"),
        ]);
    }

    [Theory]
    [InlineData("subject")]
    [InlineData("subject.reference")]
    [InlineData("focus")]
    [InlineData("focus.reference")]
    public void GivenATargetTheEnclosingReferenceDoesNotAllow_WhenItsLiteralIsResolved_ThenItIsUnresolvedLikeTheReference(string path)
    {
        // subject names a Specimen, which Observation.subject does not allow; focus says Reference.type Group of a Patient.
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Specimen","id":"s"}},
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final",
                "subject":{"reference":"Specimen/s"},"focus":[{"reference":"Patient/p","type":"Group"}]}}]}
            """);

        source.Select(path + ".resolve()", source.Entries[2].Element).ShouldBeEmpty();
        source.Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.UnresolvedReference);
    }

    [Fact]
    public void GivenAnAllowedTarget_WhenItsLiteralIsResolved_ThenItResolvesLikeTheReference()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final",
                "subject":{"reference":"Patient/p","type":"Patient"},"focus":[{"reference":"Patient/p"}]}}]}
            """);

        source.Select("subject.reference.resolve().id", source.Entries[1].Element).Values().ShouldBe(["p"]);
        source.Select("focus.reference.resolve().id", source.Entries[1].Element).Values().ShouldBe(["p"]);
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAReferenceCycle_WhenFollowedInARead_ThenTheBackEdgeIsSkippedOnceAndDistinctPathsToOneTargetAreNot()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"a","status":"final","code":{"text":"a"},
                 "hasMember":[{"reference":"Observation/b"},{"reference":"Observation/b"},{"reference":"Observation/a"}]}},
              {"resource":{"resourceType":"Observation","id":"b","status":"final","code":{"text":"b"},"hasMember":[{"reference":"Observation/a"}]}}]}
            """);
        var a = source.Entries[0].Element;

        source.Select("hasMember.resolve().code.text", a).Values().ShouldBe(["b", "b"]); // Same target twice; the self-reference is a cycle.
        source.Select("hasMember.resolve().hasMember.resolve().code.text", a).ShouldBeEmpty(); // b → a is a back-edge.
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[0].resource.hasMember[2]"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[0].resource.hasMember[2]"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.hasMember[0]"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.hasMember[0]"),
        ]);
    }

    [Fact]
    public void GivenABundleRootRead_WhenItFollowsAReferenceBackToTheResourceTheBranchStartedIn_ThenTheBackEdgeIsSkipped()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"a","status":"final","hasMember":[{"reference":"Observation/b"}]}},
              {"resource":{"resourceType":"Observation","id":"b","status":"final","hasMember":[{"reference":"Observation/a"}]}}]}
            """);

        source.Select("entry.resource.hasMember.resolve().hasMember.resolve().id").ShouldBeEmpty(); // a → b → a and b → a → b.
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.hasMember[0]"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[0].resource.hasMember[0]"),
        ]);
    }

    [Fact]
    public void GivenAMatchReachedThroughAReference_WhenResolvingFromItOnItsTrail_ThenAReferenceBackAlongTheBranchIsACycle()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"a","status":"final","hasMember":[{"reference":"Observation/b"}]}},
              {"resource":{"resourceType":"Observation","id":"b","status":"final","hasMember":[{"reference":"Observation/a"}]}}]}
            """);
        var (a, b) = (source.Entries[0], source.Entries[1]);

        var member = source.TrySelectMatches("hasMember.resolve().hasMember", a.Element).ShouldNotBeNull().ShouldHaveSingleItem();

        member.Element.Owner.ShouldBeSameAs(b);
        member.Trail.Contains(a).ShouldBeTrue();
        member.Trail.Contains(b).ShouldBeTrue();
        source.Resolve(member.Element, null, member.Trail, SourceFixture.Origin).ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.hasMember[0]")]);
    }

    [Fact]
    public void GivenATrailOfAWalker_WhenResolvingBackIntoIt_ThenItIsACycle()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"DiagnosticReport","id":"r","status":"final","code":{"text":"r"},"result":[{"reference":"Observation/o"}]}},
              {"resource":{"resourceType":"Observation","id":"o","status":"final","focus":[{"reference":"DiagnosticReport/r"}]}}]}
            """);
        var (report, observation) = (source.Entries[0], source.Entries[1]);
        var trail = ReferenceTrail.Empty.Enter(report).Enter(observation);
        var focus = source.Select("focus", observation.Element).ShouldHaveSingleItem();

        source.Resolve(focus, null, ReferenceTrail.Empty, SourceFixture.Origin).ShouldBeSameAs(report);
        source.Resolve(focus, null, trail, SourceFixture.Origin).ShouldBeNull();
        trail.Hops.ShouldBe(1);
    }

    [Fact]
    public void GivenAReadThatResolves_WhenItContinuesInTheTarget_ThenTheResultsAreOwnedByTheTarget()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"DiagnosticReport","id":"r","status":"final","code":{"text":"r"},
                 "result":[{"reference":"Observation/o1"},{"reference":"Observation/o2"}]}},
              {"resource":{"resourceType":"Observation","id":"o1","status":"final","valueQuantity":{"value":1}}},
              {"resource":{"resourceType":"Observation","id":"o2","status":"final","valueString":"x"}}]}
            """);

        var values = source.Select("result.resolve().as(Observation).value.ofType(Quantity)", source.Entries[0].Element);

        values.ShouldHaveSingleItem().Owner.ShouldBeSameAs(source.Entries[1]);
        source.ValueOf(values[0])!.Value.ToJsonString().ShouldBe("""{"value":1}""");
        source.Select("result.first().resolve().id", source.Entries[0].Element).Values().ShouldBe(["o1"]);
        source.Select("result.reference.resolve().id", source.Entries[0].Element).Values().ShouldBe(["o1", "o2"]);
        source.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"identifier":{"system":"http://x","value":"1"}}""")]
    [InlineData("""{"display":"someone"}""")]
    [InlineData("""{"reference":"Patient?identifier=http://x|1"}""")]
    [InlineData("""{"reference":"Patient/p/_history"}""")]
    [InlineData("""{"reference":"NotAType/p"}""")]
    [InlineData("""{"reference":"https://elsewhere.example/fhir/Patient/p"}""")]
    public void GivenAReferenceWithoutALocalTarget_WhenResolved_ThenOnlyThatBranchIsUnresolved(string reference)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{{{{reference}}}}}}]}
            """);

        Resolve(source, source.Entries[1], "subject").ShouldBeNull();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.subject")]);
        source.Issues[0].Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
        (source.Issues[0].MappingName, source.Issues[0].Line).ShouldBe(("test-mapping", 3));
    }

    [Fact]
    public void GivenTwoVersionsUnderDifferentSpellingsOfOneFullUrl_WhenReferenced_ThenTheExactSpellingDecidesFirst()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://a.example/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"}}},
              {"fullUrl":"HTTPS://A.EXAMPLE/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"2"}}},
              {"resource":{"resourceType":"Observation","status":"final","focus":[
                {"reference":"https://a.example/Patient/p"},{"reference":"HTTPS://A.EXAMPLE/Patient/p"},
                {"reference":"https://a.example/Patient/p/_history/1"},{"reference":"Https://a.example/Patient/p"},
                {"reference":"https://a.example/Patient/p/_history/2"}]}}]}
            """);
        var observation = source.Entries[2];

        Resolve(source, observation, "focus", 0).ShouldBeSameAs(source.Entries[0]);
        Resolve(source, observation, "focus", 1).ShouldBeSameAs(source.Entries[1]);
        Resolve(source, observation, "focus", 2).ShouldBeSameAs(source.Entries[0]);
        source.Issues.ShouldBeEmpty();

        Resolve(source, observation, "focus", 3).ShouldBeNull(); // Only equivalent to both: which version is meant is unknown.
        Resolve(source, observation, "focus", 4).ShouldBeNull(); // The exact versionless spelling decides, and it is version 1.
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[3]"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[4]"),
        ]);
    }

    [Theory]
    [InlineData("https://a.example/Patient/p/%5Fhistory/1", true)]
    [InlineData("https://a.example/Patient/p/%5fhistory/9", false)]
    [InlineData("https://a.example/Patient/p/_history/%39", false)]
    public void GivenAnEscapedHistorySuffix_WhenResolved_ThenItsVersionIsStillChecked(string reference, bool resolves)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://a.example/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"}}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"{{{{reference}}}}"}}}]}
            """);

        (Resolve(source, source.Entries[1], "subject") is not null).ShouldBe(resolves);
    }

    [Fact]
    public void GivenAnEntryWhoseFullUrlElementIsMalformed_WhenItsUrlIsReferenced_ThenItStillClaimsTheUrlAndNoOtherEntryAnswers()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://a.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}},
              {"fullUrl":"https://a.example/fhir/Patient/p","_fullUrl":5,"resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","focus":[{"reference":"https://a.example/fhir/Patient/p"}]}}]}
            """);

        source.Entries.Count.ShouldBe(3);
        Resolve(source, source.Entries[2], "focus").ShouldBeNull();
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.InvalidValue, "Bundle.entry[1].fullUrl"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.focus[0]"),
        ]);
    }

    [Fact]
    public void GivenAnEntryThatWasNotRead_WhenItsIdentityIsReferenced_ThenNoOtherEntryStandsInForIt()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"https://a.example/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"not an id"}}},
              {"resource":{"resourceType":"Patient","id":"p"}},
              {"fullUrl":"https://a.example/fhir/Observation/o","resource":{"resourceType":"Observation","id":"o","status":"final","subject":{"reference":"Patient/p"}}}]}
            """);

        source.Entries.Select(entry => entry.ViewPath).ShouldBe(["Bundle.entry[1].resource", "Bundle.entry[2].resource"]);
        Resolve(source, source.Entries[1], "subject").ShouldBeNull();
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.InvalidValue, "Bundle.entry[0].resource.meta.versionId"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.subject"),
        ]);
    }

    [Theory]
    [InlineData("https://a.example/fhir/Patient/p/_history/1")]
    [InlineData("https://a.example/fhir/Patient/other")]
    [InlineData("https://a.example/fhir/Patient/other?x=1")]
    [InlineData("not a uri")]
    public void GivenAnEntryWithAnInvalidFullUrl_WhenRead_ThenItIsReadButNeverAReferenceTarget(string fullUrl)
    {
        var source = SourceFixture.Read($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"fullUrl":"{{{{fullUrl}}}}","resource":{"resourceType":"Patient","id":"p"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/p"},"focus":[{"reference":"{{{{fullUrl}}}}"}]}}]}
            """);

        source.Entries.Count.ShouldBe(2);
        Resolve(source, source.Entries[1], "subject").ShouldBeNull();
        Resolve(source, source.Entries[1], "focus").ShouldBeNull();
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.InvalidValue, "Bundle.entry[0].fullUrl"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.subject"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[1].resource.focus[0]"),
        ]);
    }

    [Fact]
    public void GivenAnEntryWhoseIdentityCannotBeRead_WhenAnyReferenceIsResolved_ThenNoneResolves()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p","id":"q"}},
              {"resource":{"resourceType":"Patient","id":"q"}},
              {"resource":{"resourceType":"Observation","status":"final","subject":{"reference":"Patient/q"}}}]}
            """);

        source.Entries.Count.ShouldBe(2);
        Resolve(source, source.Entries[1], "subject").ShouldBeNull();
        source.Codes().ShouldBe([
            (FhirConnectIssueCodes.InvalidValue, "Bundle.entry[0].resource"),
            (FhirConnectIssueCodes.UnresolvedReference, "Bundle.entry[2].resource.subject"),
        ]);
    }

    [Fact]
    public void GivenANestedBundle_WhenResolving_ThenEachBundleIsItsOwnNamespace()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"outer"}},
              {"resource":{"resourceType":"Bundle","type":"collection","entry":[
                {"resource":{"resourceType":"Patient","id":"inner"}},
                {"resource":{"resourceType":"Observation","status":"final","focus":[{"reference":"Patient/inner"},{"reference":"Patient/outer"}]}}]}},
              {"resource":{"resourceType":"Observation","status":"final","focus":[{"reference":"Patient/inner"}]}}]}
            """);
        var nested = source.Entries[1];
        var innerObservation = nested.Entries[1];

        Resolve(source, innerObservation, "focus").ShouldBeSameAs(nested.Entries[0]);
        Resolve(source, innerObservation, "focus", 1).ShouldBeNull();
        Resolve(source, source.Entries[2], "focus").ShouldBeNull();
    }

    private static SourceResource? Resolve(FhirSource source, SourceResource owner, string element, int index = 0, string? expectedType = null)
    {
        var reference = source.Select(element, owner.Element)[index];
        return source.Resolve(reference, expectedType, ReferenceTrail.Empty, SourceFixture.Origin);
    }
}
