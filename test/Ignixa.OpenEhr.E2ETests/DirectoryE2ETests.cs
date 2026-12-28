// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

[Trait("Category", "E2E")]
public sealed class DirectoryE2ETests
{
    private const string SubfolderName = "Encounters";

    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFact]
    public async Task GivenEhr_WhenDirectoryIsCreatedReadUpdatedAndDeleted_ThenEachStepIsVisible()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string ehrId = await E2EStack.CreateEhrAsync();

        OpenEhrWriteResponse<Folder> created = await Client.CreateDirectoryAsync(ehrId, Tree("root"), cancellationToken: timeout.Token);
        string first = created.ETag.ShouldNotBeNull();
        OpenEhrResponse<Folder?> current = await Client.GetDirectoryAsync(ehrId, cancellationToken: timeout.Token);
        OpenEhrResponse<Folder?> subfolder = await Client.GetDirectoryAsync(ehrId, SubfolderName, cancellationToken: timeout.Token);
        OpenEhrWriteResponse<Folder> updated = await Client.UpdateDirectoryAsync(ehrId, first, Tree("renamed"), cancellationToken: timeout.Token);
        string second = updated.ETag.ShouldNotBeNull();
        OpenEhrResponse<Folder?> latest = await Client.GetDirectoryAsync(ehrId, cancellationToken: timeout.Token);
        OpenEhrResponse<Folder> firstVersion = await Client.GetDirectoryByVersionAsync(ehrId, first, cancellationToken: timeout.Token);
        OpenEhrResponse deleted = await Client.DeleteDirectoryAsync(ehrId, second, cancellationToken: timeout.Token);
        OpenEhrResponse<Folder?> afterDelete = await Client.GetDirectoryAsync(ehrId, cancellationToken: timeout.Token);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        Name(current.Value).ShouldBe("root");
        current.ETag.ShouldBe(first);
        Name(subfolder.Value).ShouldBe(SubfolderName);
        updated.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        second.ShouldNotBe(first);
        Name(latest.Value).ShouldBe("renamed");
        latest.ETag.ShouldBe(second);
        Name(firstVersion.Value).ShouldBe("root");
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterDelete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterDelete.Value.ShouldBeNull();
    }

    private static Folder Tree(string rootName) => new()
    {
        Name = new DvText { Value = rootName },
        ArchetypeNodeId = "at0000",
        Folders = [new Folder { Name = new DvText { Value = SubfolderName }, ArchetypeNodeId = "at0001" }],
    };

    private static string? Name(Folder? folder) => folder.ShouldNotBeNull().Name.ShouldBeOfType<DvText>().Value;
}
