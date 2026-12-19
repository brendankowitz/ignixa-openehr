// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>The EHR directory through the client against the real host: JSON, and XML in both namespaces.</summary>
public sealed class DirectoryRoundTripTests
{
    private const string SubfolderName = "Case + space é";

    [Fact]
    public async Task GivenADirectory_WhenCreatedReadUpdatedDeletedAndRestored_ThenEachStepIsVisibleThroughTheClient()
    {
        // The server stamps a first version strictly after its EHR's creation, so the clock moves on before the directory is
        // created: then the directory's commit time is exactly the clock's reading.
        var ehrCreatedAt = new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero);
        DateTimeOffset committedAt = ehrCreatedAt.AddHours(1);
        var clock = new ManualClock(ehrCreatedAt);
        await using WebFactory factory = ClientHosts.LocalDemo().WithContainer(clock.Register);
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;

        clock.Now = committedAt;
        OpenEhrWriteResponse<Folder> created = await client.CreateDirectoryAsync(ehrId, Tree("root"));
        string first = created.ETag.ShouldNotBeNull();
        OpenEhrResponse<Folder?> current = await client.GetDirectoryAsync(ehrId);
        OpenEhrResponse<Folder?> subfolder = await client.GetDirectoryAsync(ehrId, SubfolderName);
        clock.Now = committedAt.AddHours(1);
        OpenEhrWriteResponse<Folder> updated = await client.UpdateDirectoryAsync(ehrId, first, Tree("renamed"), returnPreference: OpenEhrReturn.Representation);
        string second = updated.ETag.ShouldNotBeNull();
        OpenEhrResponse<Folder?> atTime = await client.GetDirectoryAsync(ehrId, versionAtTime: committedAt.AddMinutes(30));
        OpenEhrResponse<Folder?> atCommitTime = await client.GetDirectoryAsync(ehrId, versionAtTime: committedAt);
        OpenEhrResponse<Folder?> latest = await client.GetDirectoryAsync(ehrId);
        OpenEhrResponse<Folder> exact = await client.GetDirectoryByVersionAsync(ehrId, first);
        OpenEhrResponse<Folder> exactSubfolder = await client.GetDirectoryByVersionAsync(ehrId, second, SubfolderName);
        OpenEhrApiException before = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.GetDirectoryAsync(ehrId, versionAtTime: DateTimeOffset.UnixEpoch));
        OpenEhrApiException missingPath = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetDirectoryAsync(ehrId, "no such folder"));
        OpenEhrApiException duplicate = await Should.ThrowAsync<OpenEhrApiException>(() => client.CreateDirectoryAsync(ehrId, Tree("again")));

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.Location.ShouldNotBeNull().AbsolutePath.ShouldEndWith($"/ehr/{ehrId}/directory/{first}");
        Name(current.Value).ShouldBe("root");
        current.ETag.ShouldBe(first);
        Name(subfolder.Value).ShouldBe(SubfolderName);
        subfolder.ETag.ShouldBe(first);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        Name(updated.Representation).ShouldBe("renamed");
        second.ShouldNotBe(first);
        Name(atTime.Value).ShouldBe("root");
        atTime.ETag.ShouldBe(first);
        Name(atCommitTime.Value).ShouldBe("root");
        atCommitTime.ETag.ShouldBe(first);
        Name(latest.Value).ShouldBe("renamed");
        latest.ETag.ShouldBe(second);
        Name(exact.Value).ShouldBe("root");
        Name(exactSubfolder.Value).ShouldBe(SubfolderName);
        before.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missingPath.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task GivenAStalePrecedingVersion_WhenTheDirectoryIsUpdated_Then412CarriesTheLatestETagOnTheException()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string first = (await client.CreateDirectoryAsync(ehrId, Tree("root"))).ETag!;
        OpenEhrWriteResponse<Folder> second = await client.UpdateDirectoryAsync(ehrId, first, Tree("renamed"));

        OpenEhrApiException stale = await Should.ThrowAsync<OpenEhrApiException>(() => client.UpdateDirectoryAsync(ehrId, first, Tree("lost")));
        OpenEhrApiException staleDelete = await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteDirectoryAsync(ehrId, first));
        OpenEhrResponse<Folder?> unchanged = await client.GetDirectoryAsync(ehrId);

        second.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        stale.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        stale.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        stale.ETag.ShouldBe(second.ETag);
        staleDelete.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        staleDelete.ETag.ShouldBe(second.ETag);
        Name(unchanged.Value).ShouldBe("renamed");
    }

    [Fact]
    public async Task GivenADeletedDirectory_WhenReadAndThenUpdatedWithTheDeletionVersion_Then204ThenTheDirectoryIsRestored()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string first = (await client.CreateDirectoryAsync(ehrId, Tree("root"))).ETag!;

        OpenEhrResponse deleted = await client.DeleteDirectoryAsync(ehrId, first, new OpenEhrCommitMetadata { Description = "Entered in error" });
        string deletion = deleted.ETag.ShouldNotBeNull();
        OpenEhrResponse<Folder?> current = await client.GetDirectoryAsync(ehrId);
        OpenEhrResponse<Folder?> currentWithPath = await client.GetDirectoryAsync(ehrId, SubfolderName);
        OpenEhrApiException deletedVersion = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetDirectoryByVersionAsync(ehrId, deletion));
        OpenEhrApiException againDeleted = await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteDirectoryAsync(ehrId, deletion));
        OpenEhrApiException recreated = await Should.ThrowAsync<OpenEhrApiException>(() => client.CreateDirectoryAsync(ehrId, Tree("root")));
        OpenEhrWriteResponse<Folder> restored = await client.UpdateDirectoryAsync(ehrId, deletion, Tree("restored"), returnPreference: OpenEhrReturn.Representation);
        OpenEhrResponse<Folder?> after = await client.GetDirectoryAsync(ehrId);
        OpenEhrResponse<Folder> oldVersion = await client.GetDirectoryByVersionAsync(ehrId, first);

        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        deletion.ShouldNotBe(first);
        current.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        current.Value.ShouldBeNull();
        current.ETag.ShouldBeNull();
        currentWithPath.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        currentWithPath.Value.ShouldBeNull();
        deletedVersion.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        againDeleted.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        recreated.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        restored.StatusCode.ShouldBe(HttpStatusCode.OK);
        Name(restored.Representation).ShouldBe("restored");
        Name(after.Value).ShouldBe("restored");
        after.ETag.ShouldBe(restored.ETag);
        Name(oldVersion.Value).ShouldBe("root");
    }

    [Theory]
    [InlineData(OpenEhrXmlNamespace.V2)]
    [InlineData(OpenEhrXmlNamespace.V1)]
    public async Task GivenAnXmlClient_WhenTheDirectoryIsCreatedReadAndUpdated_ThenEveryRepresentationIsXmlAndRoundTrips(OpenEhrXmlNamespace xmlNamespace)
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        var recorder = new RecordingHandler();
        using HttpClient http = factory.CreateDefaultClient(recorder);
        OpenEhrClient client = ClientHosts.XmlClient(http, factory, xmlNamespace);
        string ehrId = (await client.CreateEhrAsync()).ETag!;

        OpenEhrWriteResponse<Folder> created = await client.CreateDirectoryAsync(ehrId, Tree("root"), returnPreference: OpenEhrReturn.Representation);
        string first = created.ETag.ShouldNotBeNull();
        OpenEhrResponse<Folder?> current = await client.GetDirectoryAsync(ehrId);
        OpenEhrResponse<Folder?> subfolder = await client.GetDirectoryAsync(ehrId, SubfolderName);
        OpenEhrResponse<Folder> exact = await client.GetDirectoryByVersionAsync(ehrId, first);
        OpenEhrWriteResponse<Folder> updated = await client.UpdateDirectoryAsync(ehrId, first, Tree("renamed"), returnPreference: OpenEhrReturn.Representation);
        OpenEhrResponse<Folder?> latest = await client.GetDirectoryAsync(ehrId);

        AssertWrittenAsXml(recorder.Single(HttpMethod.Post, "/directory"), xmlNamespace);
        AssertWrittenAsXml(recorder.Single(HttpMethod.Put, "/directory"), xmlNamespace);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.MediaType.ShouldBe("application/xml");
        Name(created.Representation).ShouldBe("root");
        current.MediaType.ShouldBe("application/xml");
        Name(current.Value).ShouldBe("root");
        Name(subfolder.Value).ShouldBe(SubfolderName);
        exact.MediaType.ShouldBe("application/xml");
        Name(exact.Value).ShouldBe("root");
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        updated.MediaType.ShouldBe("application/xml");
        Name(updated.Representation).ShouldBe("renamed");
        latest.MediaType.ShouldBe("application/xml");
        Name(latest.Value).ShouldBe("renamed");
        latest.ETag.ShouldBe(updated.ETag);
    }

    // The server reads both namespaces and so does the client, so only the request itself shows which one was written.
    private static void AssertWrittenAsXml(RecordingHandler.Written write, OpenEhrXmlNamespace xmlNamespace)
    {
        (string written, string other) = xmlNamespace == OpenEhrXmlNamespace.V2
            ? (OpenEhrXml.V2NamespaceUri, OpenEhrXml.V1NamespaceUri)
            : (OpenEhrXml.V1NamespaceUri, OpenEhrXml.V2NamespaceUri);

        write.MediaType.ShouldBe("application/xml");
        write.Body.ShouldContain(written);
        write.Body.ShouldNotContain(other);
    }

    private static Folder Tree(string rootName) => new()
    {
        Name = new DvText { Value = rootName },
        ArchetypeNodeId = "at0000",
        Folders = [new Folder { Name = new DvText { Value = SubfolderName }, ArchetypeNodeId = "at0001" }],
    };

    private static string? Name(Folder? folder) => folder.ShouldNotBeNull().Name.ShouldBeOfType<DvText>().Value;
}
