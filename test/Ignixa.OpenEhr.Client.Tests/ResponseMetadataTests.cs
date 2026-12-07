// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class ResponseMetadataTests
{
    [Theory]
    [InlineData("W/\"abc::sys::1\"", "abc::sys::1")]
    [InlineData("\"abc::sys::1\"", "abc::sys::1")]
    [InlineData("abc::sys::1", "abc::sys::1")]
    public async Task GivenEtagForm_WhenReadingResponse_ThenEtagIsUnwrapped(string headerValue, string expected)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", headerValue));

        OpenEhrResponse<Ehr> response = await TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId);

        response.ETag.ShouldBe(expected);
    }

    [Fact]
    public async Task GivenNoEtag_WhenReadingResponse_ThenEtagIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        OpenEhrResponse<Ehr> response = await TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId);

        response.ETag.ShouldBeNull();
        response.Location.ShouldBeNull();
        response.LastModified.ShouldBeNull();
        response.PreferenceApplied.ShouldBeNull();
        response.OpenEhrUri.ShouldBeNull();
        response.OpenEhrVersion.ShouldBeNull();
        response.OpenEhrAuditDetails.ShouldBeNull();
    }

    [Fact]
    public async Task GivenLocationOn200_WhenReadingResponse_ThenLocationIsIgnored()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson, configure: r =>
            r.Headers.Location = new Uri("https://ehr.example.org/openehr/v1/ehr/other"));

        OpenEhrResponse<Ehr> response = await TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId);

        response.Location.ShouldBeNull();
    }

    [Fact]
    public async Task GivenRelativeLocationOn201_WhenReadingResponse_ThenResolvesAgainstRequestUri()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
            r.Headers.TryAddWithoutValidation("Location", $"ehr/{Fixtures.EhrId}"));

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync();

        response.Location.ShouldBe(new Uri($"https://ehr.example.org/openehr/v1/ehr/{Fixtures.EhrId}"));
    }

    [Fact]
    public async Task GivenWriteMetadataHeaders_WhenReadingResponse_ThenExposesLastModifiedPreferenceAppliedAndOpenEhrUri()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, Fixtures.EhrJson, configure: r =>
        {
            r.Content!.Headers.LastModified = new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero);
            r.Headers.TryAddWithoutValidation("Preference-Applied", "return=representation");
            r.Headers.TryAddWithoutValidation("openehr-uri", $"ehr:/{Fixtures.EhrId}");
        });

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync(returnPreference: OpenEhrReturn.Representation);

        response.LastModified.ShouldBe(new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero));
        response.PreferenceApplied.ShouldBe("return=representation");
        response.OpenEhrUri.ShouldBe($"ehr:/{Fixtures.EhrId}");
    }

    [Fact]
    public async Task GivenLegacyOpenEhrUriSpelling_WhenReadingResponse_ThenStillExposed()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
            r.Headers.TryAddWithoutValidation("openEHR-uri", $"ehr:/{Fixtures.EhrId}"));

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync();

        response.OpenEhrUri.ShouldBe($"ehr:/{Fixtures.EhrId}");
    }

    [Theory]
    [InlineData("openehr-version", "openehr-audit-details")]
    [InlineData("openEHR-VERSION", "openEHR-AUDIT_DETAILS")]
    public async Task GivenVersionAndAuditHeaderSpelling_WhenReadingResponse_ThenExposesBoth(string versionHeader, string auditHeader)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson, configure: r =>
        {
            r.Headers.TryAddWithoutValidation(versionHeader, "lifecycle_state.code_string=\"532\"");
            r.Headers.TryAddWithoutValidation(auditHeader, "change_type.code_string=\"251\"");
        });

        OpenEhrResponse<Ehr> response = await TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId);

        response.OpenEhrVersion.ShouldBe("lifecycle_state.code_string=\"532\"");
        response.OpenEhrAuditDetails.ShouldBe("change_type.code_string=\"251\"");
    }

    [Fact]
    public async Task GivenVersionAndAuditHeaders_WhenReadingWriteResponse_ThenExposesBoth()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("openehr-version", "lifecycle_state.code_string=\"532\"");
            r.Headers.TryAddWithoutValidation("openEHR-AUDIT_DETAILS", "change_type.code_string=\"249\"");
        });

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync();

        response.OpenEhrVersion.ShouldBe("lifecycle_state.code_string=\"532\"");
        response.OpenEhrAuditDetails.ShouldBe("change_type.code_string=\"249\"");
    }

    [Fact]
    public async Task GivenModernAndLegacyAuditHeaders_WhenReadingResponse_ThenModernWins()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("openEHR-AUDIT_DETAILS", "change_type.code_string=\"249\"");
            r.Headers.TryAddWithoutValidation("openehr-audit-details", "change_type.code_string=\"251\"");
        });

        OpenEhrResponse<Ehr> response = await TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId);

        response.OpenEhrAuditDetails.ShouldBe("change_type.code_string=\"251\"");
    }

    [Fact]
    public async Task GivenTenantAddress_WhenCallingEndpoint_ThenRequestUsesTenantBasePath()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var client = new OpenEhrClient(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org/api"), 7));

        await client.GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldBe($"https://ehr.example.org/api/tenant/7/openehr/v1/ehr/{Fixtures.EhrId}");
    }

    [Fact]
    public async Task GivenHttpClientWithOwnBaseAddress_WhenCallingEndpoint_ThenServiceAddressWins()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://elsewhere.example.org/") };
        var client = new OpenEhrClient(httpClient, OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")));

        await client.GetEhrAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldBe($"https://ehr.example.org/openehr/v1/ehr/{Fixtures.EhrId}");
    }
}
