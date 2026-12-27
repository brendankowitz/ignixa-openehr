// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class SimplifiedCompositionEndpointTests
{
    internal const string FlatType = "application/openehr.wt.flat+json";

    internal const string StructuredType = "application/openehr.wt.structured+json";

    internal const string FlatJson = """{"vitals/language|code":"en","vitals/territory|code":"GB","vitals/context/start_time":"2024-01-15T10:30:00Z"}""";

    internal const string StructuredJson = """{"vitals":{"language":[{"|code":"en"}],"territory":[{"|code":"GB"}]}}""";

    internal const string TemplateRefusal =
        "The template id must be nonblank, without leading or trailing white space, commas, slashes, backslashes or control characters, and not . or ..";

    internal const string NonAsciiTemplateRefusal =
        "This client sends only printable-ASCII template ids, because HttpClient refuses other header values by default; send a composition of this template as canonical JSON or XML.";

    private const string EhrPath = "https://ehr.example.org/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398";

    private const string TemplateId = "Vital Signs.v1";

    private const string NewVersionUid = "8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1";

    public static TheoryData<OpenEhrSimplifiedFormat, string, string> Formats => new()
    {
        { OpenEhrSimplifiedFormat.Flat, FlatType, FlatJson },
        { OpenEhrSimplifiedFormat.Structured, StructuredType, StructuredJson },
    };

    public static TheoryData<string> RefusedTemplateIds => new()
    {
        string.Empty, " ", "  \t ", "a,b", ",", "a/b", "a\\b", ".", "..", "a\u0001b", "a\u007Fb", "a\nb", " leading", "trailing ", "\ttab", "tab\t",
    };

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task GivenAFormat_WhenGetSimplifiedComposition_ThenAsksForItAndReadsTheBodyExactly(OpenEhrSimplifiedFormat format, string mediaType, string json)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, json, mediaType, r =>
        {
            r.Headers.TryAddWithoutValidation("ETag", "\"" + Fixtures.CompositionVersionUid + "\"");
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "missing-term=1");
        });

        OpenEhrResponse<OpenEhrSimplifiedComposition?> response = await TestClient.Create(handler)
            .GetSimplifiedCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid, format);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"{EhrPath}/composition/{Fixtures.CompositionVersionUidEscaped}");
        request.Header("Accept").ShouldBe(mediaType);
        request.Body.ShouldBeNull();
        OpenEhrSimplifiedComposition composition = response.Value.ShouldNotBeNull();
        composition.Format.ShouldBe(format);
        composition.ToJsonString().ShouldBe(json);
        response.MediaType.ShouldBe(mediaType);
        response.ETag.ShouldBe(Fixtures.CompositionVersionUid);
        response.SdtWarnings.ShouldNotBeNull().GetCount("missing-term").ShouldBe(1);
    }

    [Fact]
    public async Task GivenVersionAtTime_WhenGetSimplifiedComposition_ThenSendsIt()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, FlatJson, FlatType + "; charset=utf-8");

        await TestClient.Create(handler).GetSimplifiedCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, OpenEhrSimplifiedFormat.Flat, new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero));

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/composition/{Fixtures.VersionedObjectUid}?version_at_time=2024-01-15T10%3A30%3A00%2B00%3A00");
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenGetSimplifiedComposition_ThenValueIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrResponse<OpenEhrSimplifiedComposition?> response = await TestClient.Create(handler)
            .GetSimplifiedCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, OpenEhrSimplifiedFormat.Structured);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Value.ShouldBeNull();
        response.SdtWarnings.ShouldBeNull();
    }

    [Theory]
    [InlineData("[]", FlatType)]
    [InlineData("\"text\"", FlatType)]
    [InlineData("null", FlatType)]
    [InlineData("{\"a\":", FlatType)]
    [InlineData("{\"a\":\"\\ud800\"}", FlatType)]
    [InlineData(FlatJson, "application/json")]
    [InlineData(FlatJson, StructuredType)]
    [InlineData(FlatJson, "application/openehr.wt+json")]
    [InlineData(FlatJson, "text/plain")]
    [InlineData(FlatJson, null)]
    public async Task GivenABodyThatIsNotAFlatCompositionObject_WhenGetSimplifiedComposition_ThenUnreadableBody(string body, string? contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler)
            .GetSimplifiedCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, OpenEhrSimplifiedFormat.Flat));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.InnerException.ShouldBeNull();
        exception.Message.ShouldNotContain("vitals");
    }

    [Fact]
    public async Task GivenABodyNestedDeeperThan128_WhenGetSimplifiedComposition_ThenUnreadableBody()
    {
        string body = "{\"a\":" + new string('[', 128) + new string(']', 128) + "}";
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, StructuredType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler)
            .GetSimplifiedCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, OpenEhrSimplifiedFormat.Structured));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenAnUndefinedFormat_WhenGetSimplifiedComposition_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentOutOfRangeException exception = await Should.ThrowAsync<ArgumentOutOfRangeException>(() => TestClient.Create(handler)
            .GetSimplifiedCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, (OpenEhrSimplifiedFormat)2));

        exception.ParamName.ShouldBe("format");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task GivenAComposition_WhenCreateSimplifiedComposition_ThenPostsTheSnapshotBytesWithTheTemplateHeader(OpenEhrSimplifiedFormat format, string mediaType, string json)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
        {
            r.Headers.Location = new Uri($"{EhrPath}/composition/{Fixtures.CompositionVersionUidEscaped}");
            r.Headers.TryAddWithoutValidation("ETag", "\"" + NewVersionUid + "\"");
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "defaulted-time=1, other=2");
        });
        OpenEhrSimplifiedComposition composition = OpenEhrSimplifiedComposition.FromJson(format, json);

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await TestClient.Create(handler)
            .CreateSimplifiedCompositionAsync(Fixtures.EhrId, TemplateId, composition);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe($"{EhrPath}/composition");
        request.Header("Content-Type").ShouldBe(mediaType);
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Headers.Keys.ShouldContain("openehr-template-id");
        request.Header("openehr-template-id").ShouldBe(TemplateId);
        request.Header("openEHR-TEMPLATE_ID").ShouldBeNull();
        request.Headers.Keys.Where(k => k.Contains("template", StringComparison.OrdinalIgnoreCase)).ShouldBe(["openehr-template-id"]);
        request.Header("openehr-version").ShouldBeNull();
        request.BodyBytes.ShouldBe(Encoding.UTF8.GetBytes(json));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.ETag.ShouldBe(NewVersionUid);
        response.Representation.ShouldBeNull();
        response.Identifier.ShouldBeNull();
        response.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBe([new OpenEhrSdtWarning("defaulted-time", 1), new OpenEhrSdtWarning("other", 2)]);
    }

    [Fact]
    public async Task GivenTextWithWhiteSpaceAndEscapes_WhenCreateSimplifiedComposition_ThenTheBodyIsTheCallersTextUnchanged()
    {
        const string json = "{\n  \"vitals/language|code\" : \"en\",\n  \"vitals/note\" : \"\\u00e9 <&> \\\"q\\\"\"\n}";
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);

        await TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, TemplateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, json));

        handler.SingleRequest.BodyBytes.ShouldBe(Encoding.UTF8.GetBytes(json));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task GivenRepresentation_WhenCreateSimplifiedComposition_ThenAsksForTheSameFormatAndReadsIt(OpenEhrSimplifiedFormat format, string mediaType, string json)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, json, mediaType);

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, TemplateId, OpenEhrSimplifiedComposition.FromJson(format, json), returnPreference: OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Accept").ShouldBe(mediaType);
        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
        OpenEhrSimplifiedComposition representation = response.Representation.ShouldNotBeNull();
        representation.Format.ShouldBe(format);
        representation.ToJsonString().ShouldBe(json);
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenXmlFormatAndRepresentation_WhenCreateSimplifiedComposition_ThenStillAsksForTheSimplifiedFormat()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, FlatJson, FlatType);

        await TestClient.CreateXml(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, TemplateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson), returnPreference: OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Accept").ShouldBe(FlatType);
        handler.SingleRequest.Header("Content-Type").ShouldBe(FlatType);
    }

    [Fact]
    public async Task GivenIdentifier_WhenCreateSimplifiedComposition_ThenReadsTheUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, $$"""{"uid":"{{NewVersionUid}}"}""");

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, TemplateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Structured, StructuredJson), returnPreference: OpenEhrReturn.Identifier);

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
        handler.SingleRequest.Header("Prefer").ShouldBe("return=identifier");
        response.Identifier.ShouldBe(NewVersionUid);
        response.Representation.ShouldBeNull();
    }

    [Theory]
    [InlineData(Fixtures.CompositionJson, "application/json")]
    [InlineData(StructuredJson, StructuredType)]
    [InlineData("[]", FlatType)]
    public async Task GivenABodyInAnotherRepresentation_WhenCreateSimplifiedComposition_ThenUnreadableBody(string body, string contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, body, contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, TemplateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson), returnPreference: OpenEhrReturn.Representation));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenCommitMetadata_WhenCreateSimplifiedComposition_ThenSendsTheAuditHeaders()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);

        await TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId,
            TemplateId,
            OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson),
            new OpenEhrCommitMetadata { LifecycleStateCode = "532", CommitterName = "Dr Example" });

        handler.SingleRequest.Header("openehr-version").ShouldBe("lifecycle_state.code_string=\"532\"");
        handler.SingleRequest.Header("openehr-audit-details").ShouldBe("committer.name=\"Dr Example\"");
    }

    [Theory]
    [MemberData(nameof(RefusedTemplateIds))]
    public async Task GivenATemplateIdTheHeaderCannotCarry_WhenCreateSimplifiedComposition_ThenRefusesWithoutSending(string templateId)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, templateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.ParamName.ShouldBe("templateId");
        exception.Message.ShouldStartWith(TemplateRefusal);
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Blutdruck-\u00e9")]
    [InlineData("\u65e5\u672c")]
    [InlineData("a\u0085b")]
    public async Task GivenANonAsciiTemplateId_WhenCreateSimplifiedComposition_ThenRefusesAsAClientLimit(string templateId)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, templateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.ParamName.ShouldBe("templateId");
        exception.Message.ShouldStartWith(templateId == "a\u0085b" ? TemplateRefusal : NonAsciiTemplateRefusal);
        exception.Message.ShouldNotContain(templateId);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateIdWithAnUnpairedSurrogate_WhenCreateSimplifiedComposition_ThenRefusesWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        string templateId = "tpl" + new string((char)0xDC00, 1);

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, templateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.ParamName.ShouldBe("templateId");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullTemplateId_WhenCreateSimplifiedComposition_ThenThrowsArgumentNull()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentNullException exception = await Should.ThrowAsync<ArgumentNullException>(() => TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, null!, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.ParamName.ShouldBe("templateId");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Blood Pressure")]
    [InlineData("org.example::vitals.v1 (draft)!~")]
    [InlineData("a")]
    public async Task GivenAPrintableTemplateIdWithInteriorSpaces_WhenCreateSimplifiedComposition_ThenSendsItExactly(string templateId)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);

        await TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, templateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson));

        handler.SingleRequest.Header("openehr-template-id").ShouldBe(templateId);
    }

    [Fact]
    public async Task GivenANullComposition_WhenCreateSimplifiedComposition_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentNullException exception = await Should.ThrowAsync<ArgumentNullException>(
            () => TestClient.Create(handler).CreateSimplifiedCompositionAsync(Fixtures.EhrId, TemplateId, null!));

        exception.ParamName.ShouldBe("composition");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    // The server's error bodies: each item's code_string is the HTTP status; the format's code is only in the text's parentheses.
    // 406 and 415 carry the generic message and no items.
    [InlineData(HttpStatusCode.BadRequest, 400, "The request is not valid.", "A field name has a missing or malformed segment. (invalid-segment)")]
    [InlineData(HttpStatusCode.BadRequest, 400, "The request is not valid.", "Supply exactly one valid openehr-template-id header value.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, 422, "The request content is not acceptable openEHR content.", "A field the template requires is missing. (missing-required)")]
    [InlineData(HttpStatusCode.NotAcceptable, 406, "The requested media type is not supported.", null)]
    [InlineData(HttpStatusCode.UnsupportedMediaType, 415, "The request content type is not supported.", null)]
    public async Task GivenATypedRefusal_WhenCreateSimplifiedComposition_ThenRejectedWithTheServersDetailsOutsideTheMessage(HttpStatusCode status, int code, string message, string? error)
    {
        string errors = error is null
            ? "[]"
            : $$$"""[{"_type":"DV_CODED_TEXT","value":"{{{error}}}","defining_code":{"terminology_id":{"value":"local"},"code_string":"{{{code}}}"}}]""";
        string body = $$$"""{"message":"{{{message}}}","code":{{{code}}},"errors":{{{errors}}}}""";
        var handler = new FakeHttpMessageHandler().Respond(status, body, "application/json; charset=utf-8");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).CreateSimplifiedCompositionAsync(
            Fixtures.EhrId, TemplateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(status);
        exception.ServerMessage.ShouldBe(message);
        exception.Code.ShouldBe(code);
        exception.Errors.ShouldBe(error is null ? [] : [new OpenEhrErrorDetail(error, code.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
        exception.Message.ShouldNotContain("Vital");
        exception.Message.ShouldNotContain("vitals");
        exception.Message.ShouldNotContain(message);
        exception.Message.ShouldNotContain(Fixtures.EhrId);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task GivenAComposition_WhenUpdateSimplifiedComposition_ThenPutsWithIfMatchAndTheTemplateHeader(OpenEhrSimplifiedFormat format, string mediaType, string json)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("ETag", "\"" + Fixtures.NextCompositionVersionUid + "\"");
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "context-unused=4");
        });

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await TestClient.Create(handler).UpdateSimplifiedCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, TemplateId, OpenEhrSimplifiedComposition.FromJson(format, json));

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"{EhrPath}/composition/{Fixtures.VersionedObjectUid}");
        request.Header("If-Match").ShouldBe("\"" + Fixtures.CompositionVersionUid + "\"");
        request.Header("Content-Type").ShouldBe(mediaType);
        request.Header("openehr-template-id").ShouldBe(TemplateId);
        request.Header("openEHR-TEMPLATE_ID").ShouldBeNull();
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("Accept").ShouldBe("application/json");
        request.BodyBytes.ShouldBe(Encoding.UTF8.GetBytes(json));
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.ETag.ShouldBe(Fixtures.NextCompositionVersionUid);
        response.SdtWarnings.ShouldNotBeNull().GetCount("context-unused").ShouldBe(4);
    }

    [Fact]
    public async Task GivenRepresentation_WhenUpdateSimplifiedComposition_ThenReadsThe200InTheSameFormat()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, StructuredJson, StructuredType, r =>
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "assumed-reference=1"));

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await TestClient.Create(handler).UpdateSimplifiedCompositionAsync(
            Fixtures.EhrId,
            Fixtures.VersionedObjectUid,
            Fixtures.CompositionVersionUid,
            TemplateId,
            OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Structured, StructuredJson),
            new OpenEhrCommitMetadata { ChangeTypeCode = "251" },
            OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Accept").ShouldBe(StructuredType);
        handler.SingleRequest.Header("openehr-audit-details").ShouldBe("change_type.code_string=\"251\"");
        response.Representation.ShouldNotBeNull().ToJsonString().ShouldBe(StructuredJson);
        response.SdtWarnings.ShouldNotBeNull().GetCount("assumed-reference").ShouldBe(1);
    }

    [Theory]
    [InlineData("not-a-version")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::sys::1\"")]
    public async Task GivenABadPrecedingVersionUid_WhenUpdateSimplifiedComposition_ThenRefusesWithoutSending(string precedingVersionUid)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).UpdateSimplifiedCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, precedingVersionUid, TemplateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.ParamName.ShouldBe("precedingVersionUid");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(RefusedTemplateIds))]
    public async Task GivenATemplateIdTheHeaderCannotCarry_WhenUpdateSimplifiedComposition_ThenRefusesWithoutSending(string templateId)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).UpdateSimplifiedCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, templateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.ParamName.ShouldBe("templateId");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAPrecondition412_WhenUpdateSimplifiedComposition_ThenRejectedWithTheLatestETag()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.PreconditionFailed, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", "\"" + Fixtures.NextCompositionVersionUid + "\""));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).UpdateSimplifiedCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, TemplateId, OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson)));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.ETag.ShouldBe(Fixtures.NextCompositionVersionUid);
    }

    // The write answers are read by what was asked for (Prefer), not by whatever shape the body has: a representation only from
    // the sent format's exact media type, an identifier only from exact application/json. Each case runs as create and update.
    public static TheoryData<bool, string> OtherJsonTypes => new()
    {
        { false, "application/vnd.example+json" },
        { true, "application/vnd.example+json" },
        { false, StructuredType },
        { true, StructuredType },
        { false, "application/openehr.wt+json" },
        { true, "application/openehr.wt+json" },
    };

    public static TheoryData<bool> CreateAndUpdate => new() { false, true };

    [Theory]
    [MemberData(nameof(OtherJsonTypes))]
    public async Task GivenRepresentationAnsweredWithAnIdentifierUnderAnotherJsonType_WhenWriteSimplifiedComposition_ThenUnreadableBody(bool update, string contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, $$"""{"uid":"{{NewVersionUid}}"}""", contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => WriteFlatAsync(update, handler, OpenEhrReturn.Representation));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [MemberData(nameof(CreateAndUpdate))]
    public async Task GivenRepresentationAnsweredWithApplicationJsonUid_WhenWriteSimplifiedComposition_ThenUnreadableBody(bool update)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, $$"""{"uid":"{{NewVersionUid}}"}""", "application/json");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => WriteFlatAsync(update, handler, OpenEhrReturn.Representation));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [MemberData(nameof(OtherJsonTypes))]
    [InlineData(false, FlatType)]
    [InlineData(true, FlatType)]
    public async Task GivenIdentifierAnsweredUnderAnyOtherMediaType_WhenWriteSimplifiedComposition_ThenUnreadableBody(bool update, string contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, $$"""{"uid":"{{NewVersionUid}}"}""", contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => WriteFlatAsync(update, handler, OpenEhrReturn.Identifier));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [MemberData(nameof(CreateAndUpdate))]
    public async Task GivenIdentifierAnsweredWithAFlatCompositionUnderApplicationJson_WhenWriteSimplifiedComposition_ThenUnreadableBody(bool update)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, FlatJson, "application/json");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => WriteFlatAsync(update, handler, OpenEhrReturn.Identifier));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [InlineData(false, "application/json")]
    [InlineData(true, "application/json")]
    [InlineData(false, "Application/JSON; charset=utf-8")]
    [InlineData(true, "Application/JSON; charset=utf-8")]
    public async Task GivenIdentifierAnsweredUnderApplicationJson_WhenWriteSimplifiedComposition_ThenReadsTheUid(bool update, string contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, $$"""{"uid":"{{NewVersionUid}}"}""", contentType);

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await WriteFlatAsync(update, handler, OpenEhrReturn.Identifier);

        response.Identifier.ShouldBe(NewVersionUid);
        response.Representation.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(CreateAndUpdate))]
    public async Task GivenRepresentationAnsweredInTheSentFormat_WhenWriteSimplifiedComposition_ThenReadsIt(bool update)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, FlatJson, FlatType + "; charset=utf-8");

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await WriteFlatAsync(update, handler, OpenEhrReturn.Representation);

        response.Representation.ShouldNotBeNull().ToJsonString().ShouldBe(FlatJson);
        response.Identifier.ShouldBeNull();
    }

    // Minimal asks for no body, so a server that sends one anyway is read as either answer, but only from the exact types:
    // the sent format's own media type as a representation, application/json as an identifier. Anything else is unreadable.
    [Theory]
    [MemberData(nameof(CreateAndUpdate))]
    public async Task GivenMinimalAnsweredWithAnIdentifierUnderApplicationJson_WhenWriteSimplifiedComposition_ThenReadsTheUid(bool update)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, $$"""{"uid":"{{NewVersionUid}}"}""", "application/json");

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await WriteFlatAsync(update, handler, OpenEhrReturn.Minimal);

        response.Identifier.ShouldBe(NewVersionUid);
    }

    [Fact]
    public async Task GivenMinimalAnsweredWithARepresentationUnderTheSentFormat_WhenWriteSimplifiedComposition_ThenReadsIt()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, FlatJson, "application/openehr.wt.flat+json");

        OpenEhrWriteResponse<OpenEhrSimplifiedComposition> response = await WriteFlatAsync(false, handler, OpenEhrReturn.Minimal);

        response.Representation.ShouldNotBeNull().ToJsonString().ShouldBe(FlatJson);
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenMinimalAnsweredWithAFlatBodyUnderApplicationJson_WhenWriteSimplifiedComposition_ThenUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, FlatJson, "application/json");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => WriteFlatAsync(false, handler, OpenEhrReturn.Minimal));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [MemberData(nameof(OtherJsonTypes))]
    public async Task GivenMinimalAnsweredWithAnIdentifierUnderAnotherJsonType_WhenWriteSimplifiedComposition_ThenUnreadableBody(bool update, string contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(update ? HttpStatusCode.OK : HttpStatusCode.Created, $$"""{"uid":"{{NewVersionUid}}"}""", contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => WriteFlatAsync(update, handler, OpenEhrReturn.Minimal));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    private static Task<OpenEhrWriteResponse<OpenEhrSimplifiedComposition>> WriteFlatAsync(bool update, FakeHttpMessageHandler handler, OpenEhrReturn returnPreference)
    {
        OpenEhrClient client = TestClient.Create(handler);
        OpenEhrSimplifiedComposition composition = OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, FlatJson);
        return update
            ? client.UpdateSimplifiedCompositionAsync(
                Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, TemplateId, composition, returnPreference: returnPreference)
            : client.CreateSimplifiedCompositionAsync(Fixtures.EhrId, TemplateId, composition, returnPreference: returnPreference);
    }
}
