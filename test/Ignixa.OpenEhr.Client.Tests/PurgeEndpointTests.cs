// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// The tenant-admin physical delete routes (<c>/tenant/{id}/admin/ehr/...</c>), which sit beside the openEHR base, not under it.
/// </summary>
public sealed class PurgeEndpointTests
{
    private const string Admin = "https://ehr.example.org/tenant/7/admin/ehr";
    private const string FixedUuidMessage = "The versioned object uid must be a UUID in its canonical hyphenated form.";
    private const string FixedEhrUuidMessage = "The EHR id must be a UUID in its canonical hyphenated form.";

    // Keyed by name: xUnit would carry an unpaired surrogate through theory data as U+FFFD, so the bad strings are built here, at run time.
    private static readonly Dictionary<string, string> BadEhr = new()
    {
        ["empty"] = string.Empty,
        ["dot"] = ".",
        ["dot dot"] = "..",
        ["lone high surrogate"] = "secret" + '\uD800',
        ["lone low surrogate"] = "secret" + '\uDC00' + "tail",
        ["bulk route lowercase"] = "all",
        ["bulk route uppercase"] = "ALL",
        ["bulk route mixed case"] = "All",
        ["word"] = "not-a-uuid",
        ["needs escaping"] = "a/b?c",
        ["composition version uid"] = Fixtures.CompositionVersionUid,
    };

    private static readonly Dictionary<string, string> NotUuid = new()
    {
        ["empty"] = string.Empty,
        ["version uid"] = Fixtures.CompositionVersionUid,
        ["version-shaped"] = "x::y::1",
        ["word"] = "not-a-uuid",
        ["braces"] = "{" + Fixtures.VersionedObjectUid + "}",
        ["parentheses"] = "(" + Fixtures.VersionedObjectUid + ")",
        ["undelimited"] = Fixtures.VersionedObjectUid.Replace("-", string.Empty, StringComparison.Ordinal),
        ["leading space"] = " " + Fixtures.VersionedObjectUid,
        ["trailing newline"] = Fixtures.VersionedObjectUid + "\n",
        ["0x prefix"] = "0x" + Fixtures.VersionedObjectUid[2..],
        ["lone high surrogate"] = "secret" + '\uD800',
        ["lone low surrogate"] = "secret" + '\uDC00' + "tail",
    };

    public static TheoryData<string> BadEhrIds() => [.. BadEhr.Keys];

    public static TheoryData<string> NonUuids() => [.. NotUuid.Keys];

    [Fact]
    public async Task GivenNoReason_WhenPurgeEhr_ThenDeletesTheAdminRouteSendingTheDefaultReasonExplicitly()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrResponse response = await Tenant(handler).PurgeEhrAsync(Fixtures.EhrId);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("DELETE");
        request.Uri.ShouldBe($"{Admin}/{Fixtures.EhrId}?reason=GdprErasure");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Content-Type").ShouldBeNull();
        request.Header("Prefer").ShouldBeNull();
        request.Header("If-Match").ShouldBeNull();
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData(OpenEhrPurgeReason.GdprErasure, "GdprErasure")]
    [InlineData(OpenEhrPurgeReason.AdministrativeCorrection, "AdministrativeCorrection")]
    public async Task GivenAReason_WhenPurgingAnEhrOrComposition_ThenSendsItsExactName(OpenEhrPurgeReason reason, string name)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent).Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = Tenant(handler);

        await client.PurgeEhrAsync(Fixtures.EhrId, reason);
        await client.PurgeCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, reason);

        handler.Requests.Select(r => r.Uri).ShouldBe(
        [
            $"{Admin}/{Fixtures.EhrId}?reason={name}",
            $"{Admin}/{Fixtures.EhrId}/composition/{Fixtures.VersionedObjectUid}?reason={name}",
        ]);
    }

    [Fact]
    public async Task GivenNoReason_WhenPurgeComposition_ThenDeletesTheCompositionRouteWithNoBodyOrPrecondition()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrResponse response = await Tenant(handler).PurgeCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("DELETE");
        request.Uri.ShouldBe($"{Admin}/{Fixtures.EhrId}/composition/{Fixtures.VersionedObjectUid}?reason=GdprErasure");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBeNull();
        request.Header("If-Match").ShouldBeNull();
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task GivenAnUppercaseUuid_WhenPurgeComposition_ThenItIsSentAsGiven()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        string upper = Fixtures.VersionedObjectUid.ToUpperInvariant();

        await Tenant(handler).PurgeCompositionAsync(Fixtures.EhrId, upper);

        handler.SingleRequest.Uri.ShouldBe($"{Admin}/{Fixtures.EhrId}/composition/{upper}?reason=GdprErasure");
    }

    [Fact]
    public async Task GivenServerRootWithAPathPrefix_WhenPurging_ThenTheRouteIsUnderThePrefixAndTenant()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        var client = new OpenEhrClient(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org/api"), 12));

        await client.PurgeEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldBe($"https://ehr.example.org/api/tenant/12/admin/ehr/{Fixtures.EhrId}?reason=GdprErasure");
    }

    [Fact]
    public async Task GivenAnUppercaseEhrUuid_WhenPurging_ThenItIsSentAsGiven()
    {
        string upper = Fixtures.EhrId.ToUpperInvariant();
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent).Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = Tenant(handler);

        await client.PurgeEhrAsync(upper);
        await client.PurgeCompositionAsync(upper, Fixtures.VersionedObjectUid);

        handler.Requests.Select(r => r.Uri).ShouldBe(
        [
            $"{Admin}/{upper}?reason=GdprErasure",
            $"{Admin}/{upper}/composition/{Fixtures.VersionedObjectUid}?reason=GdprErasure",
        ]);
    }

    [Fact]
    public async Task GivenARepeat_WhenPurgingTwice_ThenBothAre204()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent).Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = Tenant(handler);

        OpenEhrResponse first = await client.PurgeEhrAsync(Fixtures.EhrId);
        OpenEhrResponse repeat = await client.PurgeEhrAsync(Fixtures.EhrId);

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        repeat.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        handler.Requests.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task GivenA2xxOtherThan204_WhenPurging_ThenThrowsUnexpectedStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status).Respond(status);
        OpenEhrClient client = Tenant(handler);

        OpenEhrApiException ehr = await Should.ThrowAsync<OpenEhrApiException>(() => client.PurgeEhrAsync(Fixtures.EhrId));
        OpenEhrApiException composition = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.PurgeCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid));

        ehr.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        composition.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        ehr.StatusCode.ShouldBe(status);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.MethodNotAllowed)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task GivenAnErrorStatus_WhenPurging_ThenThrowsRejectedWithTheStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => Tenant(handler).PurgeEhrAsync(Fixtures.EhrId));

        exception.StatusCode.ShouldBe(status);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Fact]
    public async Task GivenATransportFailure_WhenPurging_ThenItPropagatesUnchangedAndNothingIsRetried()
    {
        var failure = new HttpRequestException("connection reset");
        var handler = new FakeHttpMessageHandler().RespondWith(_ => throw failure);

        HttpRequestException thrown = await Should.ThrowAsync<HttpRequestException>(() => Tenant(handler).PurgeEhrAsync(Fixtures.EhrId));

        thrown.ShouldBeSameAs(failure);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnUndefinedReason_WhenPurging_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = Tenant(handler);
        const OpenEhrPurgeReason undefined = (OpenEhrPurgeReason)99;

        ArgumentOutOfRangeException ehr = await Should.ThrowAsync<ArgumentOutOfRangeException>(() => client.PurgeEhrAsync(Fixtures.EhrId, undefined));
        ArgumentOutOfRangeException composition = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => client.PurgeCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, undefined));

        ehr.ParamName.ShouldBe("reason");
        composition.ParamName.ShouldBe("reason");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(NonUuids))]
    public async Task GivenACompositionUidThatIsNotACanonicalUuid_WhenPurgeComposition_ThenThrowsFixedTextWithoutSending(string kind)
    {
        string uid = NotUuid[kind];
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => Tenant(handler).PurgeCompositionAsync(Fixtures.EhrId, uid));

        exception.ParamName.ShouldBe("versionedObjectUid");
        exception.Message.ShouldStartWith(FixedUuidMessage);
        exception.Message.ShouldNotContain("secret");
        exception.Message.ShouldNotContain("x::y");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullCompositionUid_WhenPurgeComposition_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentNullException exception = await Should.ThrowAsync<ArgumentNullException>(() => Tenant(handler).PurgeCompositionAsync(Fixtures.EhrId, null!));

        exception.ParamName.ShouldBe("versionedObjectUid");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(BadEhrIds))]
    public async Task GivenAnEhrIdThatIsNotACanonicalUuid_WhenPurging_ThenThrowsNamingEhrIdWithoutSending(string kind)
    {
        string bad = BadEhr[kind];
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = Tenant(handler);

        ArgumentException ehr = await Should.ThrowAsync<ArgumentException>(() => client.PurgeEhrAsync(bad));
        ArgumentException composition = await Should.ThrowAsync<ArgumentException>(() => client.PurgeCompositionAsync(bad, Fixtures.VersionedObjectUid));

        ehr.ParamName.ShouldBe("ehrId");
        composition.ParamName.ShouldBe("ehrId");
        ehr.Message.ShouldStartWith(FixedEhrUuidMessage);
        ehr.Message.ShouldNotContain("secret");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullEhrId_WhenPurging_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = Tenant(handler);

        ArgumentNullException ehr = await Should.ThrowAsync<ArgumentNullException>(() => client.PurgeEhrAsync(null!));
        ArgumentNullException composition = await Should.ThrowAsync<ArgumentNullException>(() => client.PurgeCompositionAsync(null!, Fixtures.VersionedObjectUid));

        ehr.ParamName.ShouldBe("ehrId");
        composition.ParamName.ShouldBe("ehrId");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenSingleTenantAddress_WhenPurging_ThenThrowsWithoutSendingBecauseThereIsNoSingleTenantAdminRoute()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = TestClient.Create(handler);

        InvalidOperationException ehr = await Should.ThrowAsync<InvalidOperationException>(() => client.PurgeEhrAsync(Fixtures.EhrId));
        InvalidOperationException composition = await Should.ThrowAsync<InvalidOperationException>(
            () => client.PurgeCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid));

        ehr.Message.ShouldContain("OpenEhrServiceAddress.ForTenant");
        composition.Message.ShouldBe(ehr.Message);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATokenProvider_WhenPurging_ThenTheCallersBearerTokenIsSent()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        var client = new OpenEhrClient(
            new HttpClient(handler),
            OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7),
            _ => ValueTask.FromResult<string?>("admin-token"));

        await client.PurgeEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Header("Authorization").ShouldBe("Bearer admin-token");
    }

    private static OpenEhrClient Tenant(FakeHttpMessageHandler handler)
        => new(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7));
}
