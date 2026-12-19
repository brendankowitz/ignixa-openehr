// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class UnsupportedFeatureTests
{
    [Fact]
    public async Task GivenUnsupportedFeatureInErrorBody_WhenRejected_ThenItIsExposedAlongsideTheOtherDetails()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.BadRequest,
            """{"message":"The AQL query uses a construct, value or result size this server cannot execute.","code":400,"errors":[],"unsupportedFeature":"TimeZoneFunctions"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.UnsupportedFeature.ShouldBe("TimeZoneFunctions");
        exception.ServerMessage.ShouldBe("The AQL query uses a construct, value or result size this server cannot execute.");
        exception.Code.ShouldBe(400);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }

    [Fact]
    public async Task GivenUnsupportedFeature_WhenRejected_ThenMessageAndToStringOmitIt()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.BadRequest, """{"message":"m","unsupportedFeature":"SecretFeatureName"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteStoredQueryWithGetAsync(new OpenEhrStoredQueryRequest("q")));

        exception.UnsupportedFeature.ShouldBe("SecretFeatureName");
        exception.Message.ShouldNotContain("SecretFeatureName");
        exception.ToString().ShouldNotContain("SecretFeatureName");
    }

    [Fact]
    public async Task GivenNoUnsupportedFeature_WhenRejected_ThenItIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.BadRequest, """{"message":"m","code":400,"errors":[]}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.UnsupportedFeature.ShouldBeNull();
        exception.ServerMessage.ShouldBe("m");
    }

    [Theory]
    [InlineData("""{"message":"m","code":400,"unsupportedFeature":7}""")]
    [InlineData("""{"message":"m","code":400,"unsupportedFeature":null}""")]
    [InlineData("""{"message":"m","code":400,"unsupportedFeature":["A"]}""")]
    [InlineData("""{"message":"m","code":400,"unsupportedFeature":{"name":"A"}}""")]
    [InlineData("""{"message":"m","code":400,"unsupportedFeature":true}""")]
    public async Task GivenNonStringUnsupportedFeature_WhenRejected_ThenItIsNullAndTheOtherDetailsAreKept(string body)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.BadRequest, body);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.UnsupportedFeature.ShouldBeNull();
        exception.ServerMessage.ShouldBe("m");
        exception.Code.ShouldBe(400);
    }

    [Theory]
    [InlineData("""{"message":"m","unsupportedFeature":"\uD800"}""")]
    [InlineData("""{"message":"m","code":400,"unsupportedFeature":"A","errors":[{"value":"\uDC00"}]}""")]
    [InlineData("""{not json""")]
    [InlineData("""["unsupportedFeature"]""")]
    public async Task GivenUnreadableErrorBody_WhenRejected_ThenUnsupportedFeatureAndEverythingElseAreNull(string body)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.BadRequest, body);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.UnsupportedFeature.ShouldBeNull();
        exception.ServerMessage.ShouldBeNull();
        exception.Code.ShouldBeNull();
        exception.Errors.ShouldBeEmpty();
        exception.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GivenUnsupportedFeatureOnASuccessBody_WhenUnreadable_ThenItIsNotCarriedOver()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, """{"unsupportedFeature":"A"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.UnsupportedFeature.ShouldBeNull();
    }
}
