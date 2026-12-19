// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>The EHR directory (<c>ehr/{ehr_id}/directory</c>): one versioned FOLDER per EHR.</summary>
public sealed class DirectoryEndpointTests
{
    private const string Directory = "https://ehr.example.org/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398/directory";
    private const string PreferXml = "application/xml, application/json;q=0.1";
    private const string FixedMessage = "The text is not valid Unicode: it holds an unpaired surrogate.";

    // Keyed by name: xUnit would carry an unpaired surrogate through theory data as U+FFFD, so the bad strings are built here, at run time.
    private static readonly Dictionary<string, string> Bad = new()
    {
        ["empty"] = string.Empty,
        ["dot"] = ".",
        ["dot dot"] = "..",
        ["lone high surrogate"] = "secret" + '\uD800',
        ["lone low surrogate"] = "secret" + '\uDC00' + "tail",
    };

    public static TheoryData<string> BadIdentifiers() => [.. Bad.Keys];

    [Fact]
    public async Task GivenFolder_WhenCreateDirectory_ThenPostsCanonicalJsonAndReadsETagAndLocation()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.DirectoryVersionUid}\"");
            r.Headers.Location = new Uri($"{Directory}/{Fixtures.DirectoryVersionUidEscaped}");
        });

        OpenEhrWriteResponse<Folder> response = await TestClient.Create(handler).CreateDirectoryAsync(Fixtures.EhrId, Fixtures.Folder());

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe(Directory);
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("If-Match").ShouldBeNull();
        request.Header("openehr-version").ShouldBeNull();
        request.Header("openehr-audit-details").ShouldBeNull();
        request.Body.ShouldBe(Fixtures.FolderJson);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.ETag.ShouldBe(Fixtures.DirectoryVersionUid);
        response.Location.ShouldBe(new Uri($"{Directory}/{Fixtures.DirectoryVersionUidEscaped}"));
        response.Representation.ShouldBeNull();
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenCommitMetadata_WhenCreateDirectory_ThenSendsTheVersionAndAuditHeaders()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        var commit = new OpenEhrCommitMetadata { LifecycleStateCode = "532", ChangeTypeCode = "249", Description = "Directory created" };

        await TestClient.Create(handler).CreateDirectoryAsync(Fixtures.EhrId, Fixtures.Folder(), commit);

        handler.SingleRequest.Header("openehr-version").ShouldBe("lifecycle_state.code_string=\"532\"");
        handler.SingleRequest.Header("openehr-audit-details").ShouldBe("change_type.code_string=\"249\",description.value=\"Directory created\"");
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenCreateDirectory_ThenReturnsTheVersionUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, $$"""{"uid":"{{Fixtures.DirectoryVersionUid}}"}""");

        OpenEhrWriteResponse<Folder> response = await TestClient.Create(handler).CreateDirectoryAsync(
            Fixtures.EhrId, Fixtures.Folder(), returnPreference: OpenEhrReturn.Identifier);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=identifier");
        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
        response.Identifier.ShouldBe(Fixtures.DirectoryVersionUid);
        response.Representation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenCreateDirectory_ThenParsesTheFolder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, Fixtures.FolderJson);

        OpenEhrWriteResponse<Folder> response = await TestClient.Create(handler).CreateDirectoryAsync(
            Fixtures.EhrId, Fixtures.Folder(), returnPreference: OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
        Folder folder = response.Representation.ShouldNotBeNull();
        folder.ArchetypeNodeId.ShouldBe("at0000");
        folder.Name.ShouldBeOfType<DvText>().Value.ShouldBe("root");
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task GivenA2xxOtherThan201_WhenCreateDirectory_ThenThrowsUnexpectedStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).CreateDirectoryAsync(Fixtures.EhrId, Fixtures.Folder()));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        exception.StatusCode.ShouldBe(status);
    }

    [Fact]
    public async Task GivenPrecedingVersion_WhenUpdateDirectory_ThenPutsWithQuotedIfMatchAnd204IsAccepted()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.NextDirectoryVersionUid}\""));

        OpenEhrWriteResponse<Folder> response = await TestClient.Create(handler).UpdateDirectoryAsync(
            Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder());

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe(Directory);
        request.Header("If-Match").ShouldBe($"\"{Fixtures.DirectoryVersionUid}\"");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Accept").ShouldBe("application/json");
        request.Body.ShouldBe(Fixtures.FolderJson);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.ETag.ShouldBe(Fixtures.NextDirectoryVersionUid);
        response.Representation.ShouldBeNull();
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenPreferRepresentationAndCommitMetadata_WhenUpdateDirectory_ThenReadsThe200Folder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson);
        var commit = new OpenEhrCommitMetadata { ChangeTypeCode = "250" };

        OpenEhrWriteResponse<Folder> response = await TestClient.Create(handler).UpdateDirectoryAsync(
            Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder(), commit, OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
        handler.SingleRequest.Header("openehr-audit-details").ShouldBe("change_type.code_string=\"250\"");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Representation.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("at0000");
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenUpdateDirectory_ThenReadsThe200Identifier()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, $$"""{"uid":"{{Fixtures.NextDirectoryVersionUid}}"}""");

        OpenEhrWriteResponse<Folder> response = await TestClient.Create(handler).UpdateDirectoryAsync(
            Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder(), returnPreference: OpenEhrReturn.Identifier);

        response.Identifier.ShouldBe(Fixtures.NextDirectoryVersionUid);
    }

    [Fact]
    public async Task GivenAStalePrecedingVersion_WhenUpdateDirectory_Then412CarriesTheLatestETag()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.PreconditionFailed, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.NextDirectoryVersionUid}\""));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).UpdateDirectoryAsync(
            Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder()));

        exception.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.ETag.ShouldBe(Fixtures.NextDirectoryVersionUid);
    }

    [Fact]
    public async Task GivenA201_WhenUpdateDirectory_ThenThrowsUnexpectedStatus()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).UpdateDirectoryAsync(
            Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder()));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Theory]
    [InlineData(Fixtures.EhrId)]
    [InlineData("")]
    [InlineData("secret")]
    [InlineData("\"" + Fixtures.DirectoryVersionUid)]
    public async Task GivenAnInvalidPrecedingVersionUid_WhenUpdatingOrDeletingTheDirectory_ThenThrowsWithoutSending(string preceding)
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);

        ArgumentException update = await Should.ThrowAsync<ArgumentException>(
            () => client.UpdateDirectoryAsync(Fixtures.EhrId, preceding, Fixtures.Folder()));
        ArgumentException delete = await Should.ThrowAsync<ArgumentException>(
            () => client.DeleteDirectoryAsync(Fixtures.EhrId, preceding));

        update.ParamName.ShouldBe("precedingVersionUid");
        delete.ParamName.ShouldBe("precedingVersionUid");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenCommitMetadata_WhenDeleteDirectory_ThenDeletesWithIfMatchAndAuditAndNoPreferOrBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.NextDirectoryVersionUid}\""));
        var commit = new OpenEhrCommitMetadata { ChangeTypeCode = "523", Description = "Entered in error" };

        OpenEhrResponse response = await TestClient.Create(handler).DeleteDirectoryAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid, commit);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("DELETE");
        request.Uri.ShouldBe(Directory);
        request.Header("If-Match").ShouldBe($"\"{Fixtures.DirectoryVersionUid}\"");
        request.Header("Prefer").ShouldBeNull();
        request.Header("Content-Type").ShouldBeNull();
        request.Header("openehr-audit-details").ShouldBe("change_type.code_string=\"523\",description.value=\"Entered in error\"");
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.ETag.ShouldBe(Fixtures.NextDirectoryVersionUid);
    }

    [Fact]
    public async Task GivenA200_WhenDeleteDirectory_ThenThrowsUnexpectedStatus()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).DeleteDirectoryAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Fact]
    public async Task GivenNoArguments_WhenGetDirectory_ThenGetsTheRootWithoutAQueryAndParsesTheFolder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"\"{Fixtures.DirectoryVersionUid}\""));

        OpenEhrResponse<Folder?> response = await TestClient.Create(handler).GetDirectoryAsync(Fixtures.EhrId);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe(Directory);
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBeNull();
        response.ETag.ShouldBe(Fixtures.DirectoryVersionUid);
        response.Value.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("at0000");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task GivenNullOrEmptyPath_WhenGetDirectory_ThenThePathParameterIsOmitted(string? path)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson).Respond(HttpStatusCode.OK, Fixtures.FolderJson);
        OpenEhrClient client = TestClient.Create(handler);

        await client.GetDirectoryAsync(Fixtures.EhrId, path);
        await client.GetDirectoryByVersionAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid, path);

        handler.Requests.Select(r => r.Uri).ShouldBe([Directory, $"{Directory}/{Fixtures.DirectoryVersionUidEscaped}"]);
    }

    [Theory]
    [InlineData("/", "%2F")]
    [InlineData("a/b", "a%2Fb")]
    [InlineData("Case + space/é", "Case%20%2B%20space%2F%C3%A9")]
    [InlineData("a&b=c?d#e", "a%26b%3Dc%3Fd%23e")]
    [InlineData("100%", "100%25")]
    public async Task GivenPath_WhenGetDirectory_ThenSendsItVerbatimAsOneEscapedQueryValue(string path, string escaped)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson).Respond(HttpStatusCode.OK, Fixtures.FolderJson);
        OpenEhrClient client = TestClient.Create(handler);

        await client.GetDirectoryAsync(Fixtures.EhrId, path);
        await client.GetDirectoryByVersionAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid, path);

        handler.Requests.Select(r => r.Uri).ShouldBe([$"{Directory}?path={escaped}", $"{Directory}/{Fixtures.DirectoryVersionUidEscaped}?path={escaped}"]);
    }

    [Fact]
    public async Task GivenTimeAndPath_WhenGetDirectory_ThenSendsVersionAtTimeThenPath()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson).Respond(HttpStatusCode.OK, Fixtures.FolderJson);
        OpenEhrClient client = TestClient.Create(handler);
        var time = new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero);

        await client.GetDirectoryAsync(Fixtures.EhrId, versionAtTime: time);
        await client.GetDirectoryAsync(Fixtures.EhrId, "sub", time);

        handler.Requests.Select(r => r.Uri).ShouldBe(
        [
            $"{Directory}?version_at_time=2024-01-15T10%3A30%3A00%2B00%3A00",
            $"{Directory}?version_at_time=2024-01-15T10%3A30%3A00%2B00%3A00&path=sub",
        ]);
    }

    [Fact]
    public async Task GivenTheSelectedVersionIsDeleted_WhenGetDirectoryReturns204_ThenValueIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrResponse<Folder?> response = await TestClient.Create(handler).GetDirectoryAsync(Fixtures.EhrId, "sub");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Value.ShouldBeNull();
        response.ETag.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnUnexpected2xx_WhenGetDirectory_ThenThrowsUnexpectedStatus()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Accepted, Fixtures.FolderJson);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetDirectoryAsync(Fixtures.EhrId));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Fact]
    public async Task GivenVersionUid_WhenGetDirectoryByVersion_ThenEscapesTheUidAndParsesTheFolder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson);

        OpenEhrResponse<Folder> response = await TestClient.Create(handler).GetDirectoryByVersionAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"{Directory}/{Fixtures.DirectoryVersionUidEscaped}");
        request.Header("Accept").ShouldBe("application/json");
        response.Value.ArchetypeNodeId.ShouldBe("at0000");
    }

    [Fact]
    public async Task GivenA204_WhenGetDirectoryByVersion_ThenThrowsUnexpectedStatusBecauseADeletedVersionIsA404()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).GetDirectoryByVersionAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Theory]
    [InlineData(OpenEhrXmlNamespace.V1, OpenEhrXml.V1NamespaceUri)]
    [InlineData(OpenEhrXmlNamespace.V2, OpenEhrXml.V2NamespaceUri)]
    public async Task GivenXmlFormat_WhenCreatingAndUpdatingTheDirectory_ThenSendsCanonicalXmlInTheChosenNamespace(OpenEhrXmlNamespace ns, string namespaceUri)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created).Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = TestClient.CreateXml(handler, ns);

        await client.CreateDirectoryAsync(Fixtures.EhrId, Fixtures.Folder());
        await client.UpdateDirectoryAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder());

        foreach (RecordedRequest request in handler.Requests)
        {
            request.Header("Content-Type").ShouldBe("application/xml");
            request.Header("Accept").ShouldBe("application/json");
            request.Body.ShouldBe(Fixtures.FolderXml(namespaceUri));
        }
    }

    [Fact]
    public async Task GivenXmlFormatAndRepresentation_WhenWritingTheDirectory_ThenAcceptPrefersXmlAndReadsTheXmlFolder()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.Created, Fixtures.FolderXml(OpenEhrXml.V1NamespaceUri), "application/xml")
            .Respond(HttpStatusCode.OK, Fixtures.FolderXml(OpenEhrXml.V2NamespaceUri), "application/xml");
        OpenEhrClient client = TestClient.CreateXml(handler);

        OpenEhrWriteResponse<Folder> created = await client.CreateDirectoryAsync(Fixtures.EhrId, Fixtures.Folder(), returnPreference: OpenEhrReturn.Representation);
        OpenEhrWriteResponse<Folder> updated = await client.UpdateDirectoryAsync(
            Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder(), returnPreference: OpenEhrReturn.Representation);

        handler.Requests.Select(r => r.Header("Accept")).ShouldBe([PreferXml, PreferXml]);
        created.Representation.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("at0000");
        updated.Representation.ShouldNotBeNull().Name.ShouldBeOfType<DvText>().Value.ShouldBe("root");
    }

    [Fact]
    public async Task GivenXmlFormat_WhenReadingTheDirectory_ThenAcceptPrefersXmlAndEitherFormatIsDecoded()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.OK, Fixtures.FolderXml(OpenEhrXml.V2NamespaceUri), "application/xml")
            .Respond(HttpStatusCode.OK, Fixtures.FolderJson)
            .Respond(HttpStatusCode.OK, Fixtures.FolderXml(OpenEhrXml.V1NamespaceUri), "application/xml");
        OpenEhrClient client = TestClient.CreateXml(handler);

        OpenEhrResponse<Folder?> current = await client.GetDirectoryAsync(Fixtures.EhrId);
        OpenEhrResponse<Folder?> fallback = await client.GetDirectoryAsync(Fixtures.EhrId, "sub");
        OpenEhrResponse<Folder> exact = await client.GetDirectoryByVersionAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid);

        handler.Requests.Select(r => r.Header("Accept")).ShouldBe([PreferXml, PreferXml, PreferXml]);
        current.Value.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("at0000");
        fallback.Value.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("at0000");
        exact.Value.ArchetypeNodeId.ShouldBe("at0000");
    }

    [Fact]
    public async Task GivenAFolderXmlCannotCarry_WhenWritingTheDirectoryInXml_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        Folder folder = Fixtures.Folder();
        folder.Name = new DvText { Value = "bad\u0000name" };

        await Should.ThrowAsync<OpenEhrXmlException>(() => TestClient.CreateXml(handler).CreateDirectoryAsync(Fixtures.EhrId, folder));

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAFolderWithAnUnpairedSurrogate_WhenWritingTheDirectoryInJson_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        Folder folder = Fixtures.Folder();
        folder.Name = new DvText { Value = "bad" + '\uD800' + "name" };

        await Should.ThrowAsync<OpenEhrJsonException>(() => TestClient.Create(handler).CreateDirectoryAsync(Fixtures.EhrId, folder));

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAFolderWithAnUnpairedSurrogate_WhenWritingTheDirectoryInXml_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        Folder folder = Fixtures.Folder();
        folder.Name = new DvText { Value = "bad" + '\uD800' + "name" };

        await Should.ThrowAsync<OpenEhrXmlException>(() => TestClient.CreateXml(handler).CreateDirectoryAsync(Fixtures.EhrId, folder));

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAFolderWithAControlCharacter_WhenWritingTheDirectoryInJson_ThenItIsSentEscaped()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        Folder folder = Fixtures.Folder();
        folder.Name = new DvText { Value = "a\u0001b" };

        await TestClient.Create(handler).CreateDirectoryAsync(Fixtures.EhrId, folder);

        handler.SingleRequest.Body.ShouldNotBeNull().ShouldContain("\"value\":\"a\\u0001b\"");
    }

    [Theory]
    [MemberData(nameof(BadIdentifiers))]
    public async Task GivenABadEhrId_WhenCallingAnyDirectoryMethod_ThenThrowsNamingEhrIdWithoutSending(string kind)
    {
        string bad = Bad[kind];
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);
        Func<Task>[] calls =
        [
            () => client.CreateDirectoryAsync(bad, Fixtures.Folder()),
            () => client.UpdateDirectoryAsync(bad, Fixtures.DirectoryVersionUid, Fixtures.Folder()),
            () => client.DeleteDirectoryAsync(bad, Fixtures.DirectoryVersionUid),
            () => client.GetDirectoryAsync(bad),
            () => client.GetDirectoryByVersionAsync(bad, Fixtures.DirectoryVersionUid),
        ];

        foreach (Func<Task> call in calls)
        {
            ArgumentException exception = await Should.ThrowAsync<ArgumentException>(call);

            exception.ParamName.ShouldBe("ehrId");
            exception.Message.ShouldNotContain("secret");
        }

        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(BadIdentifiers))]
    public async Task GivenABadVersionUid_WhenGetDirectoryByVersion_ThenThrowsNamingVersionUidWithoutSending(string kind)
    {
        string bad = Bad[kind];
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).GetDirectoryByVersionAsync(Fixtures.EhrId, bad));

        exception.ParamName.ShouldBe("versionUid");
        exception.Message.ShouldNotContain("secret");
        handler.Requests.ShouldBeEmpty();
    }

    public static TheoryData<string> UnpairedSurrogatePaths() => ["lone high surrogate", "lone low surrogate"];

    [Theory]
    [MemberData(nameof(UnpairedSurrogatePaths))]
    public async Task GivenAPathWithAnUnpairedSurrogate_WhenGetDirectory_ThenThrowsWithFixedTextWithoutSending(string kind)
    {
        string bad = Bad[kind];
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);

        ArgumentException current = await Should.ThrowAsync<ArgumentException>(() => client.GetDirectoryAsync(Fixtures.EhrId, bad));
        ArgumentException exact = await Should.ThrowAsync<ArgumentException>(() => client.GetDirectoryByVersionAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid, bad));

        foreach (ArgumentException exception in new[] { current, exact })
        {
            exception.ParamName.ShouldBe("path");
            exception.Message.ShouldStartWith(FixedMessage);
            exception.Message.ShouldNotContain("secret");
        }

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAPathOfValidSurrogatePairs_WhenGetDirectory_ThenItIsEscapedAsUtf8()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.FolderJson);

        await TestClient.Create(handler).GetDirectoryAsync(Fixtures.EhrId, "\U0001F600");

        handler.SingleRequest.Uri.ShouldBe($"{Directory}?path=%F0%9F%98%80");
    }

    [Fact]
    public async Task GivenAnUndefinedReturnPreference_WhenWritingTheDirectory_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);
        const OpenEhrReturn undefined = (OpenEhrReturn)99;

        ArgumentOutOfRangeException create = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => client.CreateDirectoryAsync(Fixtures.EhrId, Fixtures.Folder(), returnPreference: undefined));
        ArgumentOutOfRangeException update = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => client.UpdateDirectoryAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid, Fixtures.Folder(), returnPreference: undefined));

        create.ParamName.ShouldBe("returnPreference");
        update.ParamName.ShouldBe("returnPreference");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullFolder_WhenCreatingOrUpdatingTheDirectory_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);

        ArgumentNullException create = await Should.ThrowAsync<ArgumentNullException>(() => client.CreateDirectoryAsync(Fixtures.EhrId, null!));
        ArgumentNullException update = await Should.ThrowAsync<ArgumentNullException>(
            () => client.UpdateDirectoryAsync(Fixtures.EhrId, Fixtures.DirectoryVersionUid, null!));

        create.ParamName.ShouldBe("folder");
        update.ParamName.ShouldBe("folder");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task GivenAnErrorStatus_WhenCallingTheDirectory_ThenThrowsRejectedWithTheStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetDirectoryAsync(Fixtures.EhrId));

        exception.StatusCode.ShouldBe(status);
        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
    }
}
