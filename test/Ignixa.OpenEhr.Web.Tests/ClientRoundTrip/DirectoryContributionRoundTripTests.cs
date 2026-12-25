// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>The EHR directory created, updated and deleted by contribution through the client against the real host.</summary>
public sealed class DirectoryContributionRoundTripTests
{
    [Fact]
    public async Task GivenAnEhr_WhenTheDirectoryIsCreatedUpdatedAndDeletedByContribution_ThenEachStepIsVisibleThroughGetDirectory()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;

        OpenEhrWriteResponse<Contribution> created = await client.CreateContributionAsync(ehrId, Single(Create(Tree("root"))));
        OpenEhrResponse<Folder?> afterCreate = await client.GetDirectoryAsync(ehrId);
        string first = afterCreate.ETag.ShouldNotBeNull();
        OpenEhrWriteResponse<Contribution> updated = await client.CreateContributionAsync(ehrId, Single(Update(Tree("renamed"), first)));
        OpenEhrResponse<Folder?> afterUpdate = await client.GetDirectoryAsync(ehrId);
        string second = afterUpdate.ETag.ShouldNotBeNull();
        OpenEhrWriteResponse<Contribution> deleted = await client.CreateContributionAsync(ehrId, Single(OpenEhrUpdateVersion.Delete(second, Code("deleted", "523"), Audit("deleted", "523"))));
        OpenEhrResponse<Folder?> afterDelete = await client.GetDirectoryAsync(ehrId);
        OpenEhrResponse<Folder> firstVersion = await client.GetDirectoryByVersionAsync(ehrId, first);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.Location.ShouldNotBeNull();
        afterCreate.StatusCode.ShouldBe(HttpStatusCode.OK);
        Name(afterCreate.Value).ShouldBe("root");
        updated.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.ShouldNotBe(first);
        Name(afterUpdate.Value).ShouldBe("renamed");
        deleted.StatusCode.ShouldBe(HttpStatusCode.Created);
        afterDelete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterDelete.Value.ShouldBeNull();
        Name(firstVersion.Value).ShouldBe("root");
    }

    [Fact]
    public async Task GivenADirectory_WhenDeletedByContributionCarryingTheFolder_ThenTheDirectoryIsDeleted()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string first = (await client.CreateDirectoryAsync(ehrId, Tree("root"))).ETag!;

        await client.CreateContributionAsync(ehrId, Single(new OpenEhrUpdateVersion(Tree("root"), Code("deleted", "523"), Audit("deleted", "523")) { PrecedingVersionUid = first }));
        OpenEhrResponse<Folder?> afterDelete = await client.GetDirectoryAsync(ehrId);

        afterDelete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterDelete.Value.ShouldBeNull();
    }

    [Fact]
    public async Task GivenADirectoryCreatedThroughTheDirectoryRoute_WhenAContributionCreatesAnother_Then409AndTheDirectoryIsUnchanged()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string first = (await client.CreateDirectoryAsync(ehrId, Tree("root"))).ETag!;

        OpenEhrApiException conflict = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.CreateContributionAsync(ehrId, Single(Create(Tree("again"))), OpenEhrReturn.Representation));
        OpenEhrResponse<Folder?> unchanged = await client.GetDirectoryAsync(ehrId);

        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        conflict.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        Name(unchanged.Value).ShouldBe("root");
        unchanged.ETag.ShouldBe(first);
    }

    [Fact]
    public async Task GivenADeletedDirectory_WhenAContributionUpdatesItPrecededByTheDeletionVersion_ThenTheDirectoryIsRestored()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string first = (await client.CreateDirectoryAsync(ehrId, Tree("root"))).ETag!;
        string deletion = (await client.DeleteDirectoryAsync(ehrId, first)).ETag!;

        OpenEhrWriteResponse<Contribution> restored = await client.CreateContributionAsync(ehrId, Single(Update(Tree("restored"), deletion)));
        OpenEhrResponse<Folder?> afterRestore = await client.GetDirectoryAsync(ehrId);

        restored.StatusCode.ShouldBe(HttpStatusCode.Created);
        afterRestore.StatusCode.ShouldBe(HttpStatusCode.OK);
        Name(afterRestore.Value).ShouldBe("restored");
        afterRestore.ETag.ShouldNotBe(deletion);
    }

    [Fact]
    public async Task GivenADirectory_WhenAContributionCreatesAFolderAndDeletesTheDirectoryWithoutData_Then400OneDirectoryChangeAndTheDirectoryIsUnchanged()
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        string first = (await client.CreateDirectoryAsync(ehrId, Tree("root"))).ETag!;
        var contribution = new OpenEhrNewContribution(
            [Create(Tree("again")), OpenEhrUpdateVersion.Delete(first, Code("deleted", "523"), Audit("deleted", "523"))],
            Audit("creation", "249"));

        OpenEhrApiException rejected = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.CreateContributionAsync(ehrId, contribution, OpenEhrReturn.Representation));
        OpenEhrResponse<Folder?> unchanged = await client.GetDirectoryAsync(ehrId);

        rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        rejected.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        rejected.Errors.Select(error => error.Message).ShouldContain("versions: a contribution can change the EHR's directory only once.");
        Name(unchanged.Value).ShouldBe("root");
        unchanged.ETag.ShouldBe(first);
    }

    private static OpenEhrNewContribution Single(OpenEhrUpdateVersion version) =>
        new([version], Audit("creation", "249"));

    private static OpenEhrUpdateVersion Create(Folder folder) =>
        new(folder, Code("complete", "532"), Audit("creation", "249"));

    private static OpenEhrUpdateVersion Update(Folder folder, string precedingVersionUid) =>
        new(folder, Code("complete", "532"), Audit("modification", "251")) { PrecedingVersionUid = precedingVersionUid };

    private static OpenEhrUpdateAudit Audit(string changeType, string code) => new(Code(changeType, code), new PartySelf());

    private static DvCodedText Code(string value, string code) => new()
    {
        Value = value,
        DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = code },
    };

    private static Folder Tree(string rootName) => new()
    {
        Name = new DvText { Value = rootName },
        ArchetypeNodeId = "at0000",
        Folders = [new Folder { Name = new DvText { Value = "Encounters" }, ArchetypeNodeId = "at0001" }],
    };

    private static string? Name(Folder? folder) => folder.ShouldNotBeNull().Name.ShouldBeOfType<DvText>().Value;
}
