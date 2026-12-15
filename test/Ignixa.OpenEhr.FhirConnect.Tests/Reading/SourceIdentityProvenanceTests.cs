// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SourceIdentityProvenanceTests
{
    [Fact]
    public void GivenChoiceSubject_WhenRead_ThenItsReferenceIsChecked()
    {
        const string Literal = "https://example.org/fhir/Group/g";
        var before = UriIdentity.CanonicalizedChars;
        var source = SourceFixture.Read($$$"""{"resourceType":"ActivityDefinition","status":"active","subjectReference":{"reference":"{{{Literal}}}"}}""");

        source.IsRefused.ShouldBeFalse();
        (UriIdentity.CanonicalizedChars - before).ShouldBe(Literal.Length);
    }

    [Theory]
    [InlineData("focus", """ "type":5 """)]
    [InlineData("focus.reference", """ "identifier":{"system":5} """)]
    [InlineData("focus", """ "_reference":{"id":5} """)]
    public void GivenIncompleteReference_WhenFollowingIt_ThenTheReadReportsRejectedData(string selector, string member)
    {
        var source = SourceFixture.Read($$$"""{"resourceType":"Observation","focus":[{"reference":"Patient/p",{{{member}}}}]}""");
        var focus = source.Entries.Single().Element;
        var query = source.Compile(selector + ".resolve()", SourceFixture.Origin).ShouldNotBeNull();
        source.Evaluate(query, focus, new SourceScope(focus, focus), ReferenceTrail.Empty, SourceFixture.Origin,
            out var status, out _, out var rejectedAt).ShouldNotBeNull().ShouldBeEmpty();

        status.ShouldBe(SourceReadStatus.RejectedData);
        rejectedAt.ShouldNotBeNull();
    }

    [Fact]
    public void GivenCompleteReferenceWithoutType_WhenFollowingIt_ThenItResolves()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"p"}],"focus":[{"reference":"#p"}]}""");
        source.Select("focus.resolve().id", source.Entries.Single().Element).Values().ShouldBe(["p"]);
    }

    [Theory]
    [InlineData("""{"id":5}""")]
    [InlineData("""{"unknown":true}""")]
    [InlineData("""{"extension":false}""")]
    public void GivenIncompleteFullUrl_WhenScopingSubjects_ThenEachOriginIsIsolated(string metadata)
    {
        var source = SourceFixture.Read($$$"""
            {"resourceType":"Bundle","entry":[
              {"resource":{"resourceType":"Basic","id":"a"},"fullUrl":"https://example.org/Basic/a","_fullUrl":{{{metadata}}}},
              {"resource":{"resourceType":"Basic","id":"b"},"fullUrl":"https://example.org/Basic/b","_fullUrl":{{{metadata}}}}]}
            """);
        source.Entries.Count.ShouldBe(2);
        var origins = source.Entries.Select(entry => entry.SubjectOrigin).ToArray();
        origins.ShouldAllBe(origin => origin.Unusable && origin.Scope != null);
        origins[0].Scope.ShouldNotBe(origins[1].Scope);
    }

    [Theory]
    [InlineData("""{"id":5}""")]
    [InlineData("false")]
    public void GivenIncompleteOrigin_WhenReadingRelativeReference_ThenTheReadIsRejected(string metadata)
    {
        var source = SourceFixture.Read($$$"""
            {"resourceType":"Bundle","entry":[{"fullUrl":"https://example.org/Observation/o","_fullUrl":{{{metadata}}},
                "resource":{"resourceType":"Observation","id":"o","contained":[{"resourceType":"Observation","id":"inner","focus":[{"reference":"Patient/p"}]}]}}]}
            """);
        var focus = source.Entries.Single().Contained.Single().Element;
        var query = source.Compile("focus.resolve()", SourceFixture.Origin).ShouldNotBeNull();
        source.Evaluate(query, focus, new SourceScope(focus, focus), ReferenceTrail.Empty, SourceFixture.Origin,
            out var status, out _, out _).ShouldNotBeNull().ShouldBeEmpty();
        status.ShouldBe(SourceReadStatus.RejectedData);
    }

    [Theory]
    [InlineData("""{"id":5}""")]
    [InlineData("""{"unknown":true}""")]
    [InlineData("""{"extension":false}""")]
    [InlineData("false")]
    public void GivenIncompleteFullUrl_WhenIndexingEntry_ThenOnlyNegativeClaimsRemain(string metadata)
    {
        const string Url = "https://example.org/Basic/a";
        var source = SourceFixture.Read($$$"""
            {"resourceType":"Bundle","entry":[{"resource":{"resourceType":"Basic","id":"a"},"fullUrl":"{{{Url}}}","_fullUrl":{{{metadata}}}}]}
            """);
        var entry = source.Entries.Single();
        entry.FullUrl.ShouldBeNull();
        var index = entry.Namespace.ShouldNotBeNull();
        index.Find(Url, null).Failure.ShouldBe(ReferenceFailure.NotRead);
        index.Find("HTTPS://EXAMPLE.ORG/Basic/a", null).Failure.ShouldBe(ReferenceFailure.NotRead);
    }
}
