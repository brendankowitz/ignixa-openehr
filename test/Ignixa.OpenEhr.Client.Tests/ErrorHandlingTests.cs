// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class ErrorHandlingTests
{
    private const string Token = "secret-token-value";

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "The openEHR server rejected the GET request with status 400 (BadRequest).")]
    [InlineData(HttpStatusCode.NotFound, "The openEHR server rejected the GET request with status 404 (NotFound).")]
    [InlineData(HttpStatusCode.NotAcceptable, "The openEHR server rejected the GET request with status 406 (NotAcceptable).")]
    [InlineData(HttpStatusCode.RequestTimeout, "The openEHR server rejected the GET request with status 408 (RequestTimeout).")]
    [InlineData(HttpStatusCode.Conflict, "The openEHR server rejected the GET request with status 409 (Conflict).")]
    [InlineData(HttpStatusCode.UnsupportedMediaType, "The openEHR server rejected the GET request with status 415 (UnsupportedMediaType).")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "The openEHR server rejected the GET request with status 422 (UnprocessableEntity).")]
    [InlineData(HttpStatusCode.InternalServerError, "The openEHR server rejected the GET request with status 500 (InternalServerError).")]
    public async Task GivenErrorStatus_WhenCallingEndpoint_ThenThrowsApiExceptionWithStatus(HttpStatusCode status, string expectedMessage)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, """{"message":"Something failed","code":1}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.StatusCode.ShouldBe(status);
        exception.Message.ShouldBe(expectedMessage);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.ServerMessage.ShouldBe("Something failed");
        exception.Code.ShouldBe(1);
    }

    [Fact]
    public async Task GivenServerErrorBody_WhenRejected_ThenExposesCodedErrors()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.UnprocessableEntity,
            """{"message":"Composition failed validation.","code":422,"errors":[{"_type":"DV_CODED_TEXT","value":"/content[0] is required","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"VAL-001"}},{"value":"uncoded"}]}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).CreateCompositionAsync(Fixtures.EhrId, Fixtures.Composition()));

        exception.Message.ShouldBe("The openEHR server rejected the POST request with status 422 (UnprocessableEntity).");
        exception.ServerMessage.ShouldBe("Composition failed validation.");
        exception.Code.ShouldBe(422);
        exception.Errors.ShouldBe([new OpenEhrErrorDetail("/content[0] is required", "VAL-001"), new OpenEhrErrorDetail("uncoded", null)]);
    }

    [Fact]
    public async Task GivenSpecValidationErrorsBody_WhenRejected_ThenExposesValidationErrors()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.BadRequest,
            """{"message":"Invalid EHR_STATUS.","validationErrors":["is_queryable is required","subject is required"]}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).CreateEhrAsync(Fixtures.EhrStatus()));

        exception.ServerMessage.ShouldBe("Invalid EHR_STATUS.");
        exception.Code.ShouldBeNull();
        exception.Errors.ShouldBe([new OpenEhrErrorDetail("is_queryable is required", null), new OpenEhrErrorDetail("subject is required", null)]);
    }

    [Fact]
    public async Task GivenPreconditionFailedWithCurrentEtag_WhenUpdating_ThenExceptionCarriesCurrentVersion()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.PreconditionFailed, """{"message":"Version mismatch."}""", configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.NextCompositionVersionUid}\""));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).UpdateCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, Fixtures.Composition()));

        exception.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        exception.Message.ShouldBe("The openEHR server rejected the PUT request with status 412 (PreconditionFailed).");
        exception.ETag.ShouldBe(Fixtures.NextCompositionVersionUid);
    }

    [Fact]
    public async Task GivenPreconditionFailedWithInvalidUnicodeInErrorBody_WhenUpdating_ThenRejectedKeepsStatusAndEtag()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.PreconditionFailed, """{"message":"\uD800"}""", configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.NextCompositionVersionUid}\""));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).UpdateCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, Fixtures.Composition()));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        exception.ETag.ShouldBe(Fixtures.NextCompositionVersionUid);
        exception.ServerMessage.ShouldBeNull();
    }

    [Fact]
    public async Task GivenUnprocessableWithInvalidUnicodeInOneError_WhenRejected_ThenNoPartialDetails()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.UnprocessableEntity,
            """{"message":"Composition failed validation.","code":422,"errors":[{"value":"/content[0] is required"},{"value":"\uDC00"}]}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).CreateCompositionAsync(Fixtures.EhrId, Fixtures.Composition()));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        exception.ServerMessage.ShouldBeNull();
        exception.Code.ShouldBeNull();
        exception.Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("<html>Bad gateway</html>", "text/html")]
    [InlineData("{not json", "application/json")]
    [InlineData("[1,2]", "application/json")]
    public async Task GivenNonOpenEhrErrorBody_WhenRejected_ThenThrowsWithoutServerDetails(string? body, string? contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.BadGateway, body, contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        exception.ServerMessage.ShouldBeNull();
        exception.Code.ShouldBeNull();
        exception.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenSecretsInRequestAndResponse_WhenRejected_ThenMessageAndToStringOmitThem()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Forbidden, """{"message":"Patient Jane Doe is restricted"}""");
        OpenEhrClient client = TestClient.Create(handler, _ => ValueTask.FromResult<string?>(Token));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetEhrBySubjectAsync("jane-doe-mrn-123", "hospital"));

        string rendered = exception.ToString();
        rendered.ShouldNotContain(Token);
        rendered.ShouldNotContain("jane-doe-mrn-123");
        rendered.ShouldNotContain("ehr.example.org");
        rendered.ShouldNotContain("Jane Doe");
        exception.ServerMessage.ShouldBe("Patient Jane Doe is restricted");
    }

    [Theory]
    [InlineData(HttpStatusCode.Accepted)]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task GivenUnexpectedSuccessStatusForCreate_WhenCreateEhr_ThenThrowsInvalidResponse(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).CreateEhrAsync());

        exception.StatusCode.ShouldBe(status);
        exception.Message.ShouldBe($"The openEHR server sent an invalid response to the POST request with status {(int)status} ({status}): the request does not allow that status.");
        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Fact]
    public async Task GivenUnexpectedNoContentForRead_WhenGetEhr_ThenThrowsInvalidResponse()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.Message.ShouldBe("The openEHR server sent an invalid response to the GET request with status 204 (NoContent): the request does not allow that status.");
        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task GivenMalformedRepresentation_WhenGetEhr_ThenThrowsUnreadableBodyWithoutInnerException()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, """{"_type":"EHR","ehr_id":""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.Message.ShouldBe("The openEHR server sent an invalid response to the GET request with status 200 (OK): the body could not be read as the expected representation.");
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task GivenRepresentationReflectingRequestTextAsUnknownProperty_WhenGetEhr_ThenDiagnosticsOmitIt()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, $$"""{"_type":"EHR","Bearer {{Token}} jane-doe-mrn-123":true}""");
        OpenEhrClient client = TestClient.Create(handler, _ => ValueTask.FromResult<string?>(Token));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetEhrAsync(Fixtures.EhrId));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.InnerException.ShouldBeNull();
        string rendered = exception.ToString();
        rendered.ShouldNotContain(Token);
        rendered.ShouldNotContain("jane-doe-mrn-123");
    }

    [Fact]
    public async Task GivenServiceUnavailable_WhenCallingEndpoint_ThenThrowsOnceWithoutRetry()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.ServiceUnavailable).Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenTransportFailure_WhenCallingEndpoint_ThenPropagatesWithoutRetry()
    {
        var handler = new FakeHttpMessageHandler()
            .RespondWith(_ => throw new HttpRequestException("connection refused"))
            .Respond(HttpStatusCode.OK, Fixtures.EhrJson);

        HttpRequestException exception = await Should.ThrowAsync<HttpRequestException>(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId));

        exception.Message.ShouldBe("connection refused");
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCancellationDuringRequest_WhenCallingEndpoint_ThenThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHttpMessageHandler().RespondWith(async ct =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });

        Exception? exception = await Record.ExceptionAsync(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId, cts.Token));

        exception.ShouldBeAssignableTo<OperationCanceledException>();
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAlreadyCanceledToken_WhenCallingEndpoint_ThenNothingIsSent()
    {
        var handler = new FakeHttpMessageHandler();

        Exception? exception = await Record.ExceptionAsync(() => TestClient.Create(handler).GetEhrAsync(Fixtures.EhrId, new CancellationToken(canceled: true)));

        exception.ShouldBeAssignableTo<OperationCanceledException>();
        handler.Requests.ShouldBeEmpty();
    }
}
