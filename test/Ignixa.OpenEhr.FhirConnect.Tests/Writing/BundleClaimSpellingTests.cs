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
    private const string SourceUrl = "urn:uuid:bbbbbbbb-bbbb-4bbb-8bbb-000000000001";
    private const string Uuid = "urn:uuid:aaaaaaaa-aaaa-4aaa-8aaa-000000000001";
    private const string UpperUuid = "URN:UUID:aaaaaaaa-aaaa-4aaa-8aaa-000000000001";
    private const string MixedUuid = "Urn:Uuid:AAAAAAAA-aaaa-4aaa-8AAA-000000000001";
    private const string Http = "https://a.example/fhir/Patient/p";
    private const string UpperHttp = "HTTPS://A.EXAMPLE/fhir/Patient/p";
    private const string PortHttp = "https://a.example:443/fhir/Patient/p";
    private const string MixedHttp = "https://A.Example/fhir/Patient/p";
    private const string KiteUpper = "urn:uuid:AAAAAAAA-AAAA-4AAA-8AAA-000000000001";
    private const string Oid = "urn:oid:1.2.3";
    private const string UpperOid = "URN:OID:1.2.3";
    private const string MixedOid = "Urn:Oid:1.2.3";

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
    [InlineData(false, "https://a.example/fhir/Patient/%5Fhistory/../p")]
    [InlineData(true, "https://a.example/fhir/Patient/%5fhistory/../p")]
    [InlineData(false, "https://a.example/fhir/Patient/p/_%68istory/../p")]
    [InlineData(true, "file:///fixtures/%5Fhistory/../sample.json")]
    [InlineData(false, "https://a.example/fhir/Patient/p?at=/_history/2")]
    [InlineData(true, "https://a.example/fhir/Patient/p?at=/_history/2")]
    [InlineData(false, "https://a.example/fhir/Patient/p#/_history/2")]
    [InlineData(true, "https://a.example/fhir/Patient/p#/_history/2")]
    [InlineData(false, "https://a.example/fhir/Patient/p?at=/%5Fhistory/2")]
    [InlineData(true, "urn:uuid:aaaaaaaa-aaaa-4aaa-8aaa-000000000001#/_history/2")]
    public void GivenHistoryTextAnywhereInTheFullUrl_WhenAdmitting_ThenBdl8OmitsTheFullUrl(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        bundle["entry"]!.AsArray().ShouldHaveSingleItem()!.AsObject().ContainsKey("fullUrl").ShouldBeFalse();
        var issue = issues.ShouldHaveSingleItem();
        (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column)
            .ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry.fullUrl", "test.yml", 3, 5));
        issue.Message.ShouldNotContain("example");
        issue.Message.ShouldNotContain("fixtures");
    }

    [Theory]
    [InlineData(false, "https://a.example/fhir/_historyless/../Patient/p")]
    [InlineData(true, "https://a.example/fhir/Patient/p?at=_history")]
    [InlineData(false, "https://a.example/fhir/Patient/p?at=%2F_history%2F2")]
    [InlineData(true, "file:///fixtures/p%2F_history%2F2")]
    public void GivenHistoryLikeTextThatIsNotAHistorySegment_WhenAdmittingAFullUrl_ThenTheFullUrlIsPublished(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        ((string?)bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["fullUrl"]).ShouldBe(claim);
        issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(UpperOid, null, Oid, false)]
    [InlineData(Oid, null, UpperOid, false)]
    [InlineData(Oid, null, MixedOid, false)]
    [InlineData(Oid, null, Oid, false)]
    [InlineData(Oid, null, Oid + "/_history/2", false)]
    [InlineData(Oid, null, UpperOid + "/_history/2", false)]
    [InlineData(UpperOid, Oid, Oid, true)]
    [InlineData(UpperOid, Oid, UpperOid, false)]
    [InlineData(UpperOid, Oid, MixedOid, false)]
    [InlineData(Oid, UpperOid, UpperOid, true)]
    [InlineData(Oid, null, "urn:oid:1.2.30", true)]
    [InlineData(Oid, null, "urn:oid:1.2.3.0", true)]
    public void GivenAnOidClaimSpelledInAnyCase_WhenResolvingAReference_ThenTheNamespaceFoldsAndTheDottedValueDoesNot(
        string withheld, string? live, string reference, bool kept)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, live, reference);

            ((string?)observation["subject"]?["reference"]).ShouldBe(kept ? reference : null, $"nested: {nested}");
            AssertDropReported(issues, dropped: !kept);
        }
    }

    [Theory]
    [InlineData(false, "UrN:OiD:1.2.3")]
    [InlineData(true, "URN:OID:2.16.840.1.113883")]
    public void GivenAnOidFullUrlWithAMixedCaseNamespace_WhenAdmittingIt_ThenItsOriginalSpellingIsPublished(bool nested, string claim)
    {
        var (bundle, issues) = Assemble(nested, (claim, Patient("1")));

        ((string?)bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["fullUrl"]).ShouldBe(claim);
        issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Uuid, UpperUuid)]
    [InlineData(UpperUuid, Uuid)]
    [InlineData(Http, UpperHttp)]
    [InlineData(UpperHttp, Http)]
    [InlineData(Http, PortHttp)]
    [InlineData(Oid, UpperOid)]
    [InlineData(MixedOid, Oid)]
    public void GivenTwoSpellingsOfOneFullUrlAndVersion_WhenAdmitting_ThenTheFirstSpellingWinsAndTheLaterOneIsRefused(string first, string later)
    {
        foreach (var nested in new[] { false, true })
        {
            var (bundle, issues) = Assemble(nested, (first, Patient("1")), (later, Patient("1")));

            var entries = bundle["entry"]!.AsArray();
            entries.Count.ShouldBe(2, $"nested: {nested}");
            ((string?)entries[0]!["fullUrl"]).ShouldBe(first);
            entries[1]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse($"nested: {nested}");
            ((bool?)entries[1]!["resource"]!["active"]).ShouldBe(true);
            var issue = issues.ShouldHaveSingleItem();
            (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column)
                .ShouldBe((FhirConnectIssueCodes.FhirConflict, "Bundle.entry.fullUrl", "test.yml", 3, 5));
            issue.Message.ShouldNotContain("example", Case.Insensitive);
            issue.Message.ShouldNotContain("aaaa", Case.Insensitive);
            issue.Message.ShouldNotContain("1.2.3");
        }
    }

    [Theory]
    [InlineData(Uuid, UpperUuid)]
    [InlineData(UpperHttp, Http)]
    [InlineData(Oid, MixedOid)]
    public void GivenTwoSpellingsOfOneFullUrlWithDistinctVersions_WhenAdmitting_ThenBothArePublishedAsWritten(string first, string later)
    {
        foreach (var nested in new[] { false, true })
        {
            var (bundle, issues) = Assemble(nested, (first, Patient("1")), (later, Patient("2")));

            bundle["entry"]!.AsArray().Select(e => (string?)e!["fullUrl"]).ShouldBe([first, later]);
            issues.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(UpperUuid, true)]
    [InlineData(Uuid, false)]
    [InlineData(MixedUuid, false)]
    [InlineData("urn:uuid:aaaaaaaa-aaaa-4aaa-8aaa-000000000002", true)]
    public void GivenAWithheldSpellingAndALiveSpellingOfOneVersion_WhenResolvingAReference_ThenOnlyTheLiveMemberIsAdmittedAndAnExactClaimDecides(
        string reference, bool kept)
    {
        foreach (var nested in new[] { false, true })
        {
            // The withheld entry never becomes a member, so it does not take the identity from the live one.
            var input = new (string, JsonObject)[] { (Uuid, Patient("1", withhold: true)), (SourceUrl, Source(reference)), (UpperUuid, Patient("1")) };
            var (bundle, issues) = Assemble(nested, input);

            var entries = bundle["entry"]!.AsArray();
            ((string?)entries.Single(e => (string?)e!["resource"]!["resourceType"] == "Patient")!["fullUrl"]).ShouldBe(UpperUuid);
            var observation = entries.Single(e => (string?)e!["resource"]!["resourceType"] == "Observation")!["resource"]!;
            ((string?)observation["subject"]?["reference"]).ShouldBe(kept ? reference : null, $"nested: {nested}");
            AssertDropReported(issues, dropped: !kept);
            issues.ShouldNotContain(i => i.Code == FhirConnectIssueCodes.FhirConflict);
        }
    }

    [Theory]
    [InlineData(UpperUuid)]
    [InlineData(MixedUuid)]
    [InlineData(PortHttp)]
    public void GivenARefusedLaterSpelling_WhenAReferenceUsesIt_ThenItResolvesToTheAdmittedIdentityAndSurvivesWithIt(string reference)
    {
        foreach (var nested in new[] { false, true })
        {
            var first = reference == PortHttp ? Http : Uuid;
            var later = reference == PortHttp ? UpperHttp : UpperUuid;
            var (bundle, issues) = Assemble(nested, (first, Patient("1")), (later, Patient("1")), (SourceUrl, Source(reference)));

            var observation = bundle["entry"]!.AsArray().Single(e => (string?)e!["resource"]!["resourceType"] == "Observation")!["resource"]!;
            ((string?)observation["subject"]?["reference"]).ShouldBe(reference, $"nested: {nested}");
            AssertDropReported(issues, dropped: false);
        }
    }

    // Ported as data from Kite's R10p claim-key probe: withheld claim, live claim (or none), Reference, kept.
    // KiteUpper is not a valid fullUrl (its UUID is upper case), so it is a cleanup-only claim, never a live identity.
    [Theory]
    [InlineData(KiteUpper, null, KiteUpper, false)]
    [InlineData(KiteUpper, null, Uuid, false)]
    [InlineData(KiteUpper, null, MixedUuid, false)]
    [InlineData(Uuid, null, KiteUpper, false)]
    [InlineData(KiteUpper, Uuid, Uuid, true)]
    [InlineData(KiteUpper, Uuid, KiteUpper, false)]
    [InlineData(KiteUpper, Uuid, MixedUuid, false)]
    [InlineData(Uuid, KiteUpper, KiteUpper, false)]
    [InlineData(Uuid, KiteUpper, Uuid, false)]
    [InlineData(Uuid, KiteUpper, MixedUuid, false)]
    [InlineData(UpperHttp, null, UpperHttp, false)]
    [InlineData(UpperHttp, null, Http, false)]
    [InlineData(Http, null, MixedHttp, false)]
    [InlineData(Http, null, PortHttp, false)]
    [InlineData(UpperHttp, Http, Http, true)]
    [InlineData(UpperHttp, Http, UpperHttp, false)]
    [InlineData(UpperHttp, Http, MixedHttp, false)]
    [InlineData(Http, UpperHttp, UpperHttp, true)]
    [InlineData(Http, UpperHttp, PortHttp, false)]
    [InlineData(PortHttp, Http, Http, true)]
    [InlineData(PortHttp, Http, PortHttp, false)]
    [InlineData(PortHttp, Http, UpperHttp, false)]
    [InlineData(Http, PortHttp, Http + "/_history/2", false)]
    [InlineData(UpperHttp, Http, Http + "/_history/2", true)]
    [InlineData(UpperHttp, Http, UpperHttp + "/_history/1", false)]
    [InlineData(UpperHttp, Http, MixedHttp + "/_history/2", false)]
    [InlineData(Http, UpperHttp, UpperHttp + "/_history/2", true)]
    [InlineData(Http, UpperHttp, Http + "/_history/1", false)]
    [InlineData(UpperHttp, Http, "https://a.example/fhir/Patient/q/_history/2", true)]
    [InlineData(UpperOid, Oid, Oid + "/_history/2", true)]
    [InlineData(UpperOid, Oid, UpperOid + "/_history/2", false)]
    public void GivenAWithheldAndALiveSpellingOfOneIdentity_WhenAReferenceNamesAVersion_ThenItsExactVersionlessClaimDecidesFirst(
        string withheld, string? live, string reference, bool kept)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, live, reference);

            ((string?)observation["subject"]?["reference"]).ShouldBe(kept ? reference : null, $"nested: {nested}");
            AssertDropReported(issues, dropped: !kept);
        }
    }

    [Theory]
    [InlineData(Uuid, null, UpperUuid + "/_history/2", false)]
    [InlineData(Uuid, null, MixedUuid + "/_history/2", false)]
    [InlineData(UpperUuid, Uuid, MixedUuid + "/_history/2", false)]
    [InlineData(UpperUuid, Uuid, Uuid + "/_history/2", true)]
    [InlineData(UpperUuid, Uuid, UpperUuid + "/_history/2", false)]
    [InlineData(Uuid, null, "URN:UUID:aaaaaaaa-aaaa-4aaa-8aaa-000000000002/_history/2", true)]
    public void GivenAVersionedUuidReferenceInAnyCase_WhenResolving_ThenTheUuidFoldsAfterItsHistorySuffixIsRemoved(
        string withheld, string? live, string reference, bool kept)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, live, reference);

            ((string?)observation["subject"]?["reference"]).ShouldBe(kept ? reference : null, $"nested: {nested}");
            AssertDropReported(issues, dropped: !kept);
        }
    }

    [Theory]
    [InlineData("FILE:///fixtures/p.json", "file:///fixtures/p.json")]
    [InlineData("file:///fixtures/p.json", "File:///fixtures/p.json")]
    [InlineData("file://HOST/fixtures/p.json", "file://host/fixtures/p.json")]
    [InlineData("file://[2001:DB8::1]/fixtures/p.json", "file://[2001:db8::1]/fixtures/p.json")]
    [InlineData("file://[2001:db8::1]/fixtures/p.json", "file://[2001:0DB8:0::1]/fixtures/p.json")]
    [InlineData("file:/C:/fixtures/p.json", "file:///C:/fixtures/p.json")]
    [InlineData("file:///C:/fixtures/p.json", "file:/C:/fixtures/p.json")]
    [InlineData("file:///fixtures/p.json", "file://localhost/fixtures/p.json")]
    [InlineData("file:///fixtures/p.json", "file:///fixtures/a/../p.json")]
    [InlineData("file:///fixtures/p.json", "file:///fixtures/%70.json")]
    [InlineData("file:///fixtures/a%2fb.json", "file:///fixtures/a%2Fb.json")]
    [InlineData("FTP://A.EXAMPLE/p", "ftp://a.example/p")]
    [InlineData("ftp://a.example/p", "Ftp://A.Example/p")]
    [InlineData("URN:IETF:rfc:2648", "urn:ietf:rfc:2648")]
    [InlineData("urn:ietf:rfc:2648", "URN:Ietf:rfc:2648")]
    public void GivenAWithheldClaimInAnotherScheme_WhenAReferenceSpellsItsCanonicalForm_ThenTheReferenceIsDropped(string withheld, string reference)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, null, reference);

            observation.ContainsKey("subject").ShouldBeFalse($"nested: {nested}");
            AssertDropReported(issues, dropped: true);
        }
    }

    [Theory]
    [InlineData("file:///fixtures/a%5Cb.json", "file:///fixtures/a/b.json")]
    [InlineData("file:///fixtures/a%2Fb.json", "file:///fixtures/a/b.json")]
    [InlineData("file:///fixtures/p.json", "file:///fixtures/P.json")]
    [InlineData("file://host/fixtures/p.json", "file://other/fixtures/p.json")]
    [InlineData("ftp://a.example/p", "ftp://a.example/P")]
    [InlineData("urn:ietf:rfc:2648", "urn:ietf:RFC:2648")]
    public void GivenAWithheldClaimInAnotherScheme_WhenAReferenceDiffersBeyondItsCanonicalForm_ThenItStaysUnresolved(string withheld, string reference)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, null, reference);

            ((string?)observation["subject"]?["reference"]).ShouldBe(reference, $"nested: {nested}");
            AssertDropReported(issues, dropped: false);
        }
    }

    [Theory]
    [InlineData("file:///fixtures/p.json", "FILE:///fixtures/p.json")]
    [InlineData("file://host/fixtures/p.json", "file://HOST/fixtures/p.json")]
    [InlineData("file://[2001:db8::1]/fixtures/p.json", "file://[2001:DB8::1]/fixtures/p.json")]
    [InlineData("file:/C:/fixtures/p.json", "file:///C:/fixtures/p.json")]
    [InlineData("ftp://a.example/p", "FTP://A.EXAMPLE/p")]
    [InlineData("urn:ietf:rfc:2648", "URN:IETF:rfc:2648")]
    public void GivenTwoSpellingsInAnotherSchemeOfOneVersion_WhenAdmitting_ThenTheLaterOneIsRefused(string first, string later)
    {
        foreach (var nested in new[] { false, true })
        {
            var (bundle, issues) = Assemble(nested, (first, Patient("1")), (later, Patient("1")));

            var entries = bundle["entry"]!.AsArray();
            ((string?)entries[0]!["fullUrl"]).ShouldBe(first, $"nested: {nested}");
            entries[1]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse($"nested: {nested}");
            var issue = issues.ShouldHaveSingleItem();
            (issue.Code, issue.FhirPath, issue.File, issue.Line, issue.Column)
                .ShouldBe((FhirConnectIssueCodes.FhirConflict, "Bundle.entry.fullUrl", "test.yml", 3, 5));
            issue.Message.ShouldNotContain("fixtures");
            issue.Message.ShouldNotContain("example", Case.Insensitive);
        }
    }

    [Theory]
    [InlineData("?foo=bar", UpperHttp, false)]
    [InlineData("#part", UpperHttp, false)]
    [InlineData("?", UpperHttp, false)]
    [InlineData("#", UpperHttp, false)]
    [InlineData("?foo=bar", "Patient/p", false)]
    [InlineData("#part", "Patient/p", false)]
    [InlineData("?", "Patient/p/_history/2", false)]
    [InlineData("?foo=bar", Http + "?foo=bar", true)]
    public void GivenALiveFullUrlWithAQueryOrFragment_WhenAWithheldBareRestIdentityIsReferenced_ThenItClaimsNoRestIdentity(
        string suffix, string reference, bool kept)
    {
        foreach (var nested in new[] { false, true })
        {
            var source = Source(reference);
            source["id"] = "o";
            var (bundle, issues) = Assemble(nested,
                (Http, Patient("1", withhold: true)), (Http + suffix, Patient("2")), ("https://a.example/fhir/Observation/o", source));

            var entries = bundle["entry"]!.AsArray();
            ((string?)entries[0]!["fullUrl"]).ShouldBe(Http + suffix, $"nested: {nested}");
            ((string?)entries[1]!["resource"]!["subject"]?["reference"]).ShouldBe(kept ? reference : null, $"nested: {nested}");
            AssertDropReported(issues, dropped: !kept);
        }
    }

    [Theory]
    [InlineData("?foo=bar", UpperHttp)]
    [InlineData("#part", Http)]
    [InlineData("?", Http + "/_history/3")]
    public void GivenAWithheldFullUrlWithAQueryOrFragment_WhenItsPathIdentityIsReferenced_ThenTheReferenceIsStillDropped(string suffix, string reference)
    {
        foreach (var nested in new[] { false, true })
        {
            // Without a resource id or a shared base, only the claimed path identifies the withheld target.
            var withheld = Patient("1", withhold: true);
            withheld.Remove("id");
            var source = Source(reference);
            source["id"] = "o";
            var (bundle, issues) = Assemble(nested, (Http + suffix, withheld), ("https://b.example/fhir/Observation/o", source));

            bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!.AsObject().ContainsKey("subject").ShouldBeFalse($"nested: {nested}");
            AssertDropReported(issues, dropped: true);
        }
    }

    [Theory]
    [InlineData("file:/fixtures/a.json", "file:/fixtures/a.json")]
    [InlineData("file:/fixtures/a%5Cb.json", "file:/fixtures/a%5Cb.json")]
    [InlineData("file:///fixtures/a.json", "file:/fixtures/a.json")]
    [InlineData("file:/fixtures/a.json", "FILE:///fixtures/a.json")]
    public void GivenAWithheldOuterFileClaim_WhenAnInnerOrSiblingReferenceNamesIt_ThenTheReferenceIsDropped(string claim, string reference)
    {
        foreach (var nested in new[] { false, true })
        {
            var session = new WriterSession();
            var builder = new FhirBundleBuilder(session.Issues);
            builder.AddEntry(Patient("1", withhold: true), WriterSession.Origin, fullUrl: claim);
            var source = Source(reference);
            if (nested)
            {
                builder.AddEntry(new JsonObject
                {
                    ["resourceType"] = "Bundle", ["type"] = "collection",
                    ["entry"] = new JsonArray(new JsonObject { ["fullUrl"] = SourceUrl, ["resource"] = source }),
                }, WriterSession.Origin);
            }
            else
            {
                builder.AddEntry(source, WriterSession.Origin, fullUrl: SourceUrl);
            }

            var member = builder.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!;
            var observation = nested ? member["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]! : member;
            observation.AsObject().ContainsKey("subject").ShouldBeFalse($"nested: {nested}");
            var drop = session.Issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && (i.FhirPath?.EndsWith("subject.reference", StringComparison.Ordinal) ?? false))
                .ShouldHaveSingleItem();
            (drop.File, drop.Line, drop.Column).ShouldBe(("test.yml", 3, 5));
            drop.Message.ShouldNotContain("fixtures");
        }
    }

    [Theory]
    [InlineData("https://a.example/fhir/a%2fb/Patient/p", "https://a.example/fhir/a%2Fb/Patient/p")]
    [InlineData("https://a.example/fhir/a%2Fb/Patient/p", "https://a.example/fhir/a%2fb/Patient/p")]
    [InlineData("https://a.example/fhir/a%5cb/Patient/p", "https://a.example/fhir/a%5Cb/Patient/p")]
    [InlineData("https://a.example/fhir/a%3ab/Patient/p", "HTTPS://A.EXAMPLE/fhir/a%3Ab/Patient/p")]
    [InlineData("https://a.example/fhir/a%2fb/Patient/p", "https://a.example/fhir/a%2Fb/Patient/p/_history/2")]
    [InlineData("https://a.example/fhir/Patient/p?k=a%2fb", "https://a.example/fhir/Patient/p?k=a%2Fb")]
    [InlineData("https://a.example/fhir/Patient/p#a%2fb", "https://a.example/fhir/Patient/p#a%2Fb")]
    public void GivenAWithheldHttpClaimWithAnEscape_WhenAReferenceSpellsItsHexInTheOtherCase_ThenTheReferenceIsDropped(string withheld, string reference)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, null, reference);

            observation.ContainsKey("subject").ShouldBeFalse($"nested: {nested}");
            AssertDropReported(issues, dropped: true);
        }
    }

    [Theory]
    [InlineData("https://a.example/fhir/a%2fb/Patient/p", "https://a.example/fhir/a%2Fb/Patient/p")]
    [InlineData("https://a.example/fhir/Patient/p?k=a%2Fb", "https://a.example/fhir/Patient/p?k=a%2fb")]
    public void GivenTwoHttpSpellingsThatDifferInEscapeCaseOfOneVersion_WhenAdmitting_ThenTheLaterOneIsRefused(string first, string later)
    {
        foreach (var nested in new[] { false, true })
        {
            var (bundle, issues) = Assemble(nested, (first, Patient("1")), (later, Patient("1")));

            var entries = bundle["entry"]!.AsArray();
            ((string?)entries[0]!["fullUrl"]).ShouldBe(first, $"nested: {nested}");
            entries[1]!.AsObject().ContainsKey("fullUrl").ShouldBeFalse($"nested: {nested}");
            var issue = issues.ShouldHaveSingleItem();
            (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirConflict, "Bundle.entry.fullUrl"));
        }
    }

    [Theory]
    [InlineData("https://a.example/fhir/a%2Fb/Patient/p", "Patient/p")]
    [InlineData("https://a.example/fhir/a%2Fb/Patient/p", "Patient/p/_history/2")]
    [InlineData(Uuid, "https://a.example/fhir/a%2Fb/Patient/p")]
    [InlineData(Uuid, "https://a.example/fhir/a%2Fb/Patient/p/_history/2")]
    public void GivenALiveSourceWhoseBaseHasAnEscape_WhenItReferencesAWithheldTargetInTheOtherHexCase_ThenTheBasesMatchAndTheReferenceIsDropped(
        string withheld, string reference)
    {
        foreach (var nested in new[] { false, true })
        {
            var source = Source(reference);
            source["id"] = "o";
            var (bundle, issues) = Assemble(nested, (withheld, Patient("1", withhold: true)), ("https://a.example/fhir/a%2fb/Observation/o", source));

            bundle["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"]!.AsObject().ContainsKey("subject").ShouldBeFalse($"nested: {nested}");
            AssertDropReported(issues, dropped: true);
        }
    }

    [Theory]
    [InlineData("file://[fe80::1%25eth0]/fixtures/p.json", "file://[fe80::1]/fixtures/p.json", "file://[FE80::1]/fixtures/p.json", true)]
    [InlineData("https://[fe80::1%25eth0]/fhir/Patient/p", "https://[fe80::1]/fhir/Patient/p", "https://[FE80::1]/fhir/Patient/p", true)]
    [InlineData("https://[::1/64]/fhir/Patient/p", "https://[::1]/fhir/Patient/p", "https://[0::1]/fhir/Patient/p", true)]
    [InlineData("file://[::1/64]/fixtures/p.json", "file://[::1]/fixtures/p.json", "file://[0::1]/fixtures/p.json", true)]
    [InlineData("https://[fe80::1%25eth0]/fhir/Patient/p", "https://[fe80::1]/fhir/Patient/p", "https://[FE80::1%25eth0]/fhir/Patient/p", false)]
    [InlineData("file://[::1/64]/fixtures/p.json", "file://[::1]/fixtures/p.json", "file://[::1/64]/fixtures/p.json/_history/2", false)]
    public void GivenAWithheldIpLiteralWithAZoneOrPrefix_WhenAReferenceNamesTheLivePlainAddress_ThenOnlyTheWithheldSpellingIsDropped(
        string withheld, string live, string reference, bool kept)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, live, reference);

            ((string?)observation["subject"]?["reference"]).ShouldBe(kept ? reference : null, $"nested: {nested}");
            AssertDropReported(issues, dropped: !kept);
        }
    }

    [Theory]
    [InlineData("https://[2001:DB8::A/64]/fhir/Patient/p", "https://[2001:db8::a/64]/fhir/Patient/p", false)]
    [InlineData("https://[2001:DB8::A/64]:8443/fhir/Patient/p", "HTTPS://[2001:db8::a/64]:8443/fhir/Patient/p", false)]
    [InlineData("file://[2001:DB8::A/64]/fixtures/p.json", "file://[2001:db8::a/64]/fixtures/p.json", false)]
    [InlineData("https://User@[2001:DB8::A/64]/fhir/Patient/p", "https://User@[2001:db8::a/64]/fhir/Patient/p", false)]
    [InlineData("https://User@[2001:DB8::A/64]/fhir/Patient/p", "https://user@[2001:db8::a/64]/fhir/Patient/p", true)]
    [InlineData("https://[::/64]/fhir/Patient/p", "https://[::/64]/fhir/Patient/q", true)]
    [InlineData("https://[::1?X]/fhir/Patient/p", "https://[::1?x]/fhir/Patient/p", false)]
    [InlineData("https://[::1#X]/fhir/Patient/p", "https://[::1#x]/fhir/Patient/p", false)]
    [InlineData("https://[::1]/fhir/Patient/p?K", "https://[::1]/fhir/Patient/p?k", true)]
    [InlineData("https://Us[er@A.EXAMPLE/fhir/Patient/p", "https://Us[er@a.example/fhir/Patient/p", false)]
    [InlineData("https://Us[er@A.EXAMPLE/fhir/Patient/p", "https://us[er@a.example/fhir/Patient/p", true)]
    public void GivenAWithheldBracketedHostWithDelimiterText_WhenAReferenceDiffersOnlyInHostCase_ThenTheHostIsOneUnitAndFolds(
        string withheld, string reference, bool kept)
    {
        foreach (var nested in new[] { false, true })
        {
            var (observation, issues) = Resolve(nested, withheld, null, reference);

            ((string?)observation["subject"]?["reference"]).ShouldBe(kept ? reference : null, $"nested: {nested}");
            AssertDropReported(issues, dropped: !kept);
        }
    }

    private static (JsonObject Observation, List<FhirConnectIssue> Issues) Resolve(bool nested, string withheld, string? live, string reference)
    {
        List<(string, JsonObject)> input = [(withheld, Patient("1", withhold: true)), (SourceUrl, Source(reference))];
        if (live is not null)
        {
            input.Add((live, Patient("2")));
        }

        var (bundle, issues) = Assemble(nested, [.. input]);
        var entries = bundle["entry"]!.AsArray();
        entries.Count.ShouldBe(live is null ? 1 : 2);
        return (entries.Single(e => (string?)e!["resource"]!["resourceType"] == "Observation")!["resource"]!.AsObject(), issues);
    }

    private static void AssertDropReported(List<FhirConnectIssue> issues, bool dropped)
    {
        var drops = issues.Where(i => i.Code == FhirConnectIssueCodes.UnresolvedReference && i.FhirPath == "Observation.subject.reference").ToList();
        if (!dropped)
        {
            drops.ShouldBeEmpty();
            return;
        }

        var drop = drops.ShouldHaveSingleItem();
        (drop.File, drop.Line, drop.Column).ShouldBe(("test.yml", 3, 5));
        drop.Message.ShouldNotContain("example");
        drop.Message.ShouldNotContain("1.2.3");
        drop.Message.ShouldNotContain("aaaa", Case.Insensitive);
    }

    private static JsonObject Source(string reference) => new()
    {
        ["resourceType"] = "Observation", ["status"] = "final", ["subject"] = new JsonObject { ["reference"] = reference },
    };

    private static JsonObject Patient(string version, bool withhold = false)
    {
        var meta = new JsonObject { ["versionId"] = version };
        if (withhold)
        {
            // An unresolvable label reference withholds the whole entry.
            meta["security"] = new JsonArray(new JsonObject
            {
                ["extension"] = new JsonArray(new JsonObject { ["url"] = "urn:test", ["valueReference"] = new JsonObject { ["reference"] = "#missing" } }),
            });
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
