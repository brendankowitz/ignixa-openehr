// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The directory is reached only through the directory requests: the composition, EHR_STATUS and generic versioned-object
/// reads scope by kind, so a directory's uid is not found there; a contribution refuses a VERSION&lt;FOLDER&gt; (the
/// contribution path for FOLDER is not offered yet) and cannot delete or change the directory through a composition
/// version; and the item tag requests tag compositions and EHR_STATUSes only.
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
    public async Task GivenAContributionWithAFolderVersion_WhenCommitted_ThenItIsRefusedAsInvalidAndNothingIsCommitted()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        EhrView other = await _directory.CreateEhrAsync();
        int commitsBefore = App.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> create = await CommitAsync(
            other.EhrId, new ContributionVersionInput(OpenEhrTestRm.Folder(), null, ApplicationHarness.ChangeType(OpenEhrTerms.Creation)));
        OpenEhrResult<ContributionView> update = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Folder("changed"), directory.Uid, ApplicationHarness.ChangeType(OpenEhrTerms.Modification)));

        create.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["versions[0]: data must be a COMPOSITION or an EHR_STATUS."]);
        update.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["versions[0]: data must be a COMPOSITION or an EHR_STATUS."]);
        App.UnitOfWork.Commits.Count.ShouldBe(commitsBefore);
        (await _directory.GetAsync(other.EhrId)).Problem.ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory."));
        (await _directory.GetAsync(ehr.EhrId)).Value.Version.Uid.Value.ShouldBe(directory.Uid.Value);
    }

    [Fact]
    public async Task GivenAContributionDeleteCarryingAFolder_WhenCommitted_ThenItIsRefusedAndTheCompositionIsNotDeleted()
    {
        // A delete's content is otherwise ignored, so FOLDER data must be refused before the delete is planned, or the
        // folder would be dropped and the composition the delete names deleted.
        EhrView ehr = await _directory.CreateEhrAsync();
        VersionView composition = await App.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commitsBefore = App.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> withFolder = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Folder(), composition.Uid, ApplicationHarness.ChangeType(OpenEhrTerms.Deleted)));

        withFolder.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["versions[0]: data must be a COMPOSITION or an EHR_STATUS."]);
        App.UnitOfWork.Commits.Count.ShouldBe(commitsBefore);
        VersionView latest = (await App.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, composition.Uid.ObjectIdPart, null), CancellationToken.None)).Value;
        latest.Uid.Value.ShouldBe(composition.Uid.Value);
        latest.IsDeleted.ShouldBeFalse();

        // A data-less delete of the same version still deletes it.
        OpenEhrResult<ContributionView> dataless = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(null, composition.Uid, ApplicationHarness.ChangeType(OpenEhrTerms.Deleted)));
        dataless.IsSuccess.ShouldBeTrue();
        (await App.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, composition.Uid.ObjectIdPart, null), CancellationToken.None)).Value.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAContributionVersionNamingTheDirectory_WhenItDeletesOrUpdatesItAsAComposition_ThenInvalidAndNothingIsCommitted()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        int commitsBefore = App.UnitOfWork.Commits.Count;
        const string KindsDiffer = "The version's content and its preceding version are of different kinds (composition, directory).";

        OpenEhrResult<ContributionView> delete = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(null, directory.Uid, ApplicationHarness.ChangeType(OpenEhrTerms.Deleted)));
        OpenEhrResult<ContributionView> update = await CommitAsync(
            ehr.EhrId, new ContributionVersionInput(OpenEhrTestRm.Composition(), directory.Uid, ApplicationHarness.ChangeType(OpenEhrTerms.Modification)));

        delete.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([KindsDiffer]);
        update.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([KindsDiffer]);
        App.UnitOfWork.Commits.Count.ShouldBe(commitsBefore);
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.IsDeleted.ShouldBeFalse();
        latest.Version.Uid.Value.ShouldBe(directory.Uid.Value);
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

    private Task<OpenEhrResult<ContributionView>> CommitAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        App.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);
}
