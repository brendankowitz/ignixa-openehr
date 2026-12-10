// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// How the spelling of a fullUrl decides its validity, its admission and the References it answers, through both the
/// outer builder and a supplied nested Bundle.
/// </summary>
public class BundleClaimSpellingTests
{
    [Theory]
    [InlineData(false, "https://[::1/64]/fhir/Patient/p")]
    [InlineData(true, "https://[::1/64]/fhir/Patient/p")]
    [InlineData(false, "https://[fe80::1/10]/fhir/Patient/p")]
    [InlineData(true, "https://[fe80::1%25eth0]/fhir/Patient/p")]
    [InlineData(false, "https://[fe80::1%25eth0]/fhir/Patient/p")]
    [InlineData(false, "file://[::1/64]/fixtures/sample.json")]
    public void GivenAnIpLiteralWithAPrefixLengthOrZone_WhenAdmittingAFullUrl_ThenOnlyTheFullUrlIsOmitted(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        var member = bundle["entry"]!.AsArray().ShouldHaveSingleItem()!.AsObject();
        member.ContainsKey("fullUrl").ShouldBeFalse();
        ((bool?)member["resource"]!["active"]).ShouldBe(true);
        var issue = issues.ShouldHaveSingleItem();
        (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column)
            .ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl", "test.yml", 3, 5));
        issue.Message.ShouldNotContain("::1");
        issue.Message.ShouldNotContain("eth0");
    }

    [Theory]
    [InlineData(false, "https://[::1]/fhir/Patient/p")]
    [InlineData(true, "https://[::1]/fhir/Patient/p")]
    [InlineData(false, "https://[2001:DB8::1]:8443/fhir/Patient/p")]
    [InlineData(false, "https://[::ffff:192.0.2.1]/fhir/Patient/p")]
    [InlineData(true, "file://[2001:db8::1]/fixtures/sample.json")]
    public void GivenAPlainIpv6Literal_WhenAdmittingAFullUrl_ThenItsOriginalSpellingIsPublished(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        ((string?)bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["fullUrl"]).ShouldBe(claim);
        issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, "file:/C:/fixtures/a%5Cb.json")]
    [InlineData(true, "file:/C:/fixtures/a%5Cb.json")]
    [InlineData(false, "file://host/fixtures/a%5cb.json")]
    [InlineData(true, "file:///fixtures/a%5C%5Cb.json")]
    [InlineData(false, "file:///fixtures/a%2Fb.json")]
    [InlineData(true, "file:///fixtures/p%2F_history%2F2")]
    public void GivenAnEncodedSeparatorInAFilePath_WhenAdmittingAFullUrl_ThenItIsPathDataAndTheOriginalSpellingIsPublished(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        ((string?)bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["fullUrl"]).ShouldBe(claim);
        issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, @"file:/C:/fixtures/a\b.json")]
    [InlineData(true, @"file:///fixtures/a\b.json")]
    [InlineData(false, @"https://a.example/fhir\Patient/p")]
    public void GivenALiteralBackslash_WhenAdmittingAFullUrl_ThenOnlyTheFullUrlIsOmitted(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        bundle["entry"]!.AsArray().ShouldHaveSingleItem()!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
        var issue = issues.ShouldHaveSingleItem();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl"));
        issue.Message.ShouldNotContain("fixtures");
    }

    [Theory]
    [InlineData(false, "https://a.example/fhir/Patient/_history/../p")]
    [InlineData(true, "https://a.example/fhir/Patient/_history/../p")]
    [InlineData(false, "https://a.example/fhir/Patient/p/_history/2/../..")]
    [InlineData(true, "file:///fixtures/_history/../sample.json")]
    [InlineData(false, "https://a.example/fhir/Patient/p/_history/2/..")]
    [InlineData(true, "https://a.example/fhir/Patient/p/%5Fhistory/2")]
    public void GivenAHistorySegmentInTheWrittenOrNormalizedPath_WhenAdmittingAFullUrl_ThenBdl8OmitsTheFullUrl(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        bundle["entry"]!.AsArray().ShouldHaveSingleItem()!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
        var issue = issues.ShouldHaveSingleItem();
        (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column)
            .ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl", "test.yml", 3, 5));
        issue.Message.ShouldNotContain("example");
    }

    [Theory]
    [InlineData(false, "https://a.example/fhir/Patient/p?at=/_history/2")]
    [InlineData(true, "https://a.example/fhir/Patient/p#/_history/2")]
    [InlineData(false, "https://a.example/fhir/_historyless/../Patient/p")]
    public void GivenHistoryTextOutsideAPathSegment_WhenAdmittingAFullUrl_ThenTheFullUrlIsPublished(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        ((string?)bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["fullUrl"]).ShouldBe(claim);
        issues.ShouldBeEmpty();
    }

    private static JsonObject Patient(string version) => new()
    {
        ["resourceType"] = "Patient", ["id"] = "p", ["meta"] = new JsonObject { ["versionId"] = version }, ["active"] = true,
    };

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
