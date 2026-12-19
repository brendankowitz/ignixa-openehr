// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// Outside the directory requests and contributions (<see cref="DirectoryContributionTests"/>), the directory is not
/// reached: the composition, EHR_STATUS and generic versioned-object reads scope by kind, so a directory's uid is not
/// found there; and the item tag requests tag compositions and EHR_STATUSes only.
/// </summary>
public sealed class DirectoryScopingTests
{
    private static readonly TenantId Tenant = DirectoryHarness.Tenant;
    private readonly DirectoryHarness _directory = new();

    private ApplicationHarness App => _directory.App;

    [Fact]
    public async Task GivenADirectory_WhenReadThroughTheCompositionAndEhrStatusRoutes_ThenItIsNotFound()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        var uid = Guid.Parse(directory.Uid.ObjectIdPart);
        var noComposition = new OpenEhrProblem.NotFound("The EHR has no composition with this uid.");
        var noStatus = new OpenEhrProblem.NotFound("The EHR has no EHR_STATUS with this uid.");

        (await App.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, uid.ToString("D"), null), CancellationToken.None))
            .Problem.ShouldBe(noComposition);
        (await App.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, directory.Uid.Value!, null), CancellationToken.None))
            .Problem.ShouldBe(noComposition);
        (await App.GetVersionedObject.HandleAsync(
            new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, uid), CancellationToken.None)).Problem.ShouldBe(noComposition);
        (await App.GetVersionedObject.HandleAsync(
            new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.EhrStatus, uid), CancellationToken.None)).Problem.ShouldBe(noStatus);
        (await App.GetVersion.HandleAsync(
            new GetVersionQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, uid, directory.Uid, null), CancellationToken.None)).Problem.ShouldBe(noComposition);
        (await App.GetRevisionHistory.HandleAsync(
            new GetRevisionHistoryQuery(Tenant, ehr.EhrId, VersionedObjectKind.Composition, uid), CancellationToken.None)).Problem.ShouldBe(noComposition);
        (await App.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(Tenant, ehr.EhrId, directory.Uid, null), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotFound("The EHR_STATUS has no version with this uid."));
    }

    [Fact]
    public async Task GivenTheFolderKindWithoutAUid_WhenAGenericVersionedReadIsHandled_ThenInvalidRatherThanAThrow()
    {
        EhrView ehr = await _directory.CreateEhrAsync();

        (await App.GetVersionedObject.HandleAsync(
            new GetVersionedObjectQuery(Tenant, ehr.EhrId, VersionedObjectKind.Folder, null), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["A versioned directory is identified by its uid."]);
    }

    [Fact]
    public async Task GivenTheFolderKind_WhenAnItemTagRequestIsHandled_ThenItThrowsAsAProgrammerError()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        string uid = directory.Uid.ObjectIdPart;

        await Should.ThrowAsync<ArgumentException>(() => new GetItemTagsHandler(App.Store, App.Store).HandleAsync(
            new GetItemTagsQuery(Tenant, ehr.EhrId, VersionedObjectKind.Folder, uid), CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(() => new SetItemTagsHandler(App.Store, App.Store).HandleAsync(
            new SetItemTagsCommand(Tenant, ehr.EhrId, VersionedObjectKind.Folder, uid, [new ItemTagInput("k", null, null)]), CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(() => new DeleteItemTagHandler(App.Store, App.Store).HandleAsync(
            new DeleteItemTagCommand(Tenant, ehr.EhrId, VersionedObjectKind.Folder, uid, "k"), CancellationToken.None));

        // A uid that can name no stored target builds no target, so only the handler's own check refuses the kind.
        await Should.ThrowAsync<ArgumentException>(() => new GetItemTagsHandler(App.Store, App.Store).HandleAsync(
            new GetItemTagsQuery(Tenant, ehr.EhrId, VersionedObjectKind.Folder, $"{uid}::ext"), CancellationToken.None));
    }
}
