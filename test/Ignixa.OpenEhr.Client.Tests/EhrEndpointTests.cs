// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class EhrEndpointTests
{
    [Fact]
    public async Task GivenNoStatus_WhenCreateEhr_ThenPostsWithoutBodyAndReadsEtagAndLocation()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.EhrId}\"");
            r.Headers.Location = new Uri($"https://ehr.example.org/openehr/v1/ehr/{Fixtures.EhrId}");
        });

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync();

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe("https://ehr.example.org/openehr/v1/ehr");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Content-Type").ShouldBeNull();
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.ETag.ShouldBe(Fixtures.EhrId);
        response.Location.ShouldBe(new Uri($"https://ehr.example.org/openehr/v1/ehr/{Fixtures.EhrId}"));
        response.Representation.ShouldBeNull();
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenStatusAndPreferRepresentation_WhenCreateEhr_ThenPostsCanonicalStatusAndParsesEhr()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, Fixtures.EhrJson);

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync(Fixtures.EhrStatus(), OpenEhrReturn.Representation);

        RecordedRequest request = handler.SingleRequest;
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Prefer").ShouldBe("return=representation");
        request.Body.ShouldBe(Fixtures.EhrStatusJson);
        Ehr ehr = response.Representation.ShouldNotBeNull();
        ehr.EhrId.ShouldNotBeNull().Value.ShouldBe(Fixtures.EhrId);
        ehr.SystemId.ShouldNotBeNull().Value.ShouldBe("openEHRSys.example.com");
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenCreateEhr_ThenReturnsUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, $$"""{"uid":"{{Fixtures.EhrId}}"}""");

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync(returnPreference: OpenEhrReturn.Identifier);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=identifier");
        response.Identifier.ShouldBe(Fixtures.EhrId);
        response.Representation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenIdentifierWithInvalidUnicodeEscape_WhenCreateEhr_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, """{"uid":"\uD800"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).CreateEhrAsync(returnPreference: OpenEhrReturn.Identifier));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task GivenEhrId_WhenCreateEhrWithId_ThenPutsToEhrIdPath()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);

        await TestClient.Create(handler).CreateEhrWithIdAsync(Fixtures.EhrId, Fixtures.EhrStatus());

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"https://ehr.example.org/openehr/v1/ehr/{Fixtures.EhrId}");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Body.ShouldBe(Fixtures.EhrStatusJson);
    }

    [Fact]
    public async Task GivenEhrId_WhenGetEhr_ThenGetsAndParsesEhr()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        OpenEhrResponse<Ehr> response = await TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"https://ehr.example.org/openehr/v1/ehr/{Fixtures.EhrId}");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBeNull();
        response.Value.EhrId.ShouldNotBeNull().Value.ShouldBe(Fixtures.EhrId);
    }

    [Fact]
    public async Task GivenSubject_WhenGetEhrBySubject_ThenEscapesQueryParameters()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        await TestClient.Create(handler).GetEhrBySubjectAsync("patient 1&2+3", "https://fhir.example.org/Id/mrn");

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/openehr/v1/ehr?subject_id=patient%201%262%2B3&subject_namespace=https%3A%2F%2Ffhir.example.org%2FId%2Fmrn");
    }

    [Fact]
    public async Task GivenIdWithReservedCharacters_WhenGetEhr_ThenSegmentIsPercentEncoded()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        await TestClient.Create(handler).GetEhrAsync("a/b?c#d e");

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/openehr/v1/ehr/a%2Fb%3Fc%23d%20e");
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("")]
    public async Task GivenDotOrEmptySegment_WhenGetEhr_ThenThrowsWithoutSending(string ehrId)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).GetEhrAsync(ehrId));

        exception.ParamName.ShouldBe("ehrId");
        handler.Requests.ShouldBeEmpty();
    }
}
