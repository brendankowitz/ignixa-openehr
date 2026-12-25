// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// A contribution carries VERSION&lt;FOLDER&gt; as the directory requests write it: a creation (249) creates the EHR's
/// directory and sets its link, an update (250, 251, 252) changes or restores it, a deletion (523) deletes it logically, the
/// kind of a delete coming from its stored preceding version; the directory bounds and rules apply as on the directory
/// requests; a contribution changes the directory at most once; and a storage without the directory capability answers
/// 501 before anything is read.
/// </summary>
public sealed class DirectoryContributionTests
{
    private const string OnlyOnce = "versions: a contribution can change the EHR's directory only once.";
    private const string NotSupported = "This server's storage does not support the EHR directory.";

    private static readonly TenantId Tenant = DirectoryHarness.Tenant;
    private readonly DirectoryHarness _directory = new();

    private ApplicationHarness App => _directory.App;

    public static TheoryData<string> UpdateChangeTypes => [OpenEhrTerms.Amendment, OpenEhrTerms.Modification, OpenEhrTerms.Synthesis];

    [Fact]
    public async Task GivenAnEhrWithoutADirectory_WhenAContributionCreatesAFolder_ThenItIsTheEhrsDirectoryAsVersionOne()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        App.Time.Advance(TimeSpan.FromMinutes(1));
        Folder folder = OpenEhrTestRm.Folder("from a contribution");

        ContributionView contribution = (await _directory.CommitAsync(ehr.EhrId, Version(folder, null, OpenEhrTerms.Creation))).Value;

        ContributionVersionRef version = contribution.Versions.ShouldHaveSingleItem();
        version.Kind.ShouldBe(VersionedObjectKind.Folder);
        version.Uid.TrunkVersion.ShouldBe(1);
        (await App.Store.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(Guid.Parse(version.Uid.ObjectIdPart));
        DirectoryView stored = (await _directory.GetAsync(ehr.EhrId)).Value;
        stored.Version.Uid.Value.ShouldBe(version.Uid.Value);
        stored.Version.ContributionUid.ShouldBe(contribution.Uid);
        Folder read = stored.Folder.ShouldNotBeNull();
        read.Uid.ShouldBeOfType<ObjectVersionId>().Value.ShouldBe(version.Uid.Value);
        read.Name!.Value.ShouldBe("from a contribution");
        read.Folders.ShouldNotBeNull().ShouldHaveSingleItem().Items.ShouldNotBeNull().ShouldHaveSingleItem();
        folder.Uid.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(UpdateChangeTypes))]
    public async Task GivenADirectory_WhenAContributionUpdatesItWithAnUpdateChangeType_ThenTheNextVersionHoldsTheNewFolder(string changeType)
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();

        ContributionView contribution = (await _directory.CommitAsync(
            ehr.EhrId, Version(DirectoryHarness.Folder("changed"), directory.Uid, changeType))).Value;

        ContributionVersionRef version = contribution.Versions.ShouldHaveSingleItem();
        version.Kind.ShouldBe(VersionedObjectKind.Folder);
        version.Uid.Value.ShouldBe($"{directory.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::2");
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.Version.Uid.Value.ShouldBe(version.Uid.Value);
        latest.Version.CommitAudit.ChangeType!.DefiningCode!.CodeString.ShouldBe(changeType);
        latest.Folder.ShouldNotBeNull().Name!.Value.ShouldBe("changed");
    }

    [Fact]
    public async Task GivenADirectoryDeletedThroughItsRoute_WhenAContributionUpdatesTheDeletion_ThenTheSameDirectoryIsRestored()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView deleted = (await _directory.DeleteAsync(ehr.EhrId, directory.Uid.Value!)).Value;

        ContributionView contribution = (await _directory.CommitAsync(
            ehr.EhrId, Version(DirectoryHarness.Folder("restored"), deleted.Uid, OpenEhrTerms.Modification))).Value;

        contribution.Versions.ShouldHaveSingleItem().Uid.Value.ShouldBe($"{directory.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::3");
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.IsDeleted.ShouldBeFalse();
        latest.Folder.ShouldNotBeNull().Name!.Value.ShouldBe("restored");
        (await App.Store.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(Guid.Parse(directory.Uid.ObjectIdPart));
    }

    [Fact]
    public async Task GivenADirectory_WhenAContributionDeletesItWithoutData_ThenItIsLogicallyDeletedAndItsLinkKept()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();

        ContributionView contribution = (await _directory.CommitAsync(ehr.EhrId, Version(null, directory.Uid, OpenEhrTerms.Deleted))).Value;

        ContributionVersionRef version = contribution.Versions.ShouldHaveSingleItem();
        version.Kind.ShouldBe(VersionedObjectKind.Folder);
        version.Uid.TrunkVersion.ShouldBe(2);
        (await _directory.GetAsync(ehr.EhrId)).Value.IsDeleted.ShouldBeTrue();
        (await App.Store.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(Guid.Parse(directory.Uid.ObjectIdPart));
        (await _directory.CreateAsync(ehr.EhrId, OpenEhrTestRm.Folder())).Problem
            .ShouldBe(new OpenEhrProblem.AlreadyExists("The EHR already has a directory."));
        (await _directory.CommitAsync(ehr.EhrId, Version(null, version.Uid, OpenEhrTerms.Deleted))).Problem
            .ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The directory is already deleted."]);
    }

    [Fact]
    public async Task GivenADirectory_WhenAContributionDeleteCarriesAFolder_ThenTheDirectoryIsDeleted()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();

        ContributionView contribution = (await _directory.CommitAsync(
            ehr.EhrId, Version(OpenEhrTestRm.Folder("ignored"), directory.Uid, OpenEhrTerms.Deleted))).Value;

        contribution.Versions.ShouldHaveSingleItem().Kind.ShouldBe(VersionedObjectKind.Folder);
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.IsDeleted.ShouldBeTrue();
        latest.Version.Data.ShouldBeNull();
    }

    [Fact]
    public async Task GivenACompositionAndADirectory_WhenAContributionDeletesTheCompositionWithoutData_ThenOnlyTheCompositionIsDeleted()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView composition = await App.CreateCompositionAsync(Tenant, ehr.EhrId);

        ContributionView contribution = (await _directory.CommitAsync(ehr.EhrId, Version(null, composition.Uid, OpenEhrTerms.Deleted))).Value;

        contribution.Versions.ShouldHaveSingleItem().Kind.ShouldBe(VersionedObjectKind.Composition);
        (await App.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, composition.Uid.ObjectIdPart, null), CancellationToken.None))
            .Value.IsDeleted.ShouldBeTrue();
        (await _directory.GetAsync(ehr.EhrId)).Value.Version.Uid.Value.ShouldBe(directory.Uid.Value);
    }

    [Fact]
    public async Task GivenAFolderCreateAndACompositionCreate_WhenCommittedTogether_ThenBothAreInOneContributionAndTheItemIsKeptUnresolved()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        App.Time.Advance(TimeSpan.FromMinutes(1));
        const string Referenced = "0c3d7a52-1f0e-4f43-9a8b-6d2e1c4b5a69";
        Folder folder = DirectoryHarness.Folder("root");
        folder.Items = [DirectoryHarness.Item(Referenced)];

        ContributionView contribution = (await _directory.CommitAsync(
            ehr.EhrId,
            Version(folder, null, OpenEhrTerms.Creation),
            Version(OpenEhrTestRm.Composition("filed"), null, OpenEhrTerms.Creation))).Value;

        contribution.Versions.Select(v => v.Kind).ShouldBe([VersionedObjectKind.Folder, VersionedObjectKind.Composition]);
        DirectoryView directory = (await _directory.GetAsync(ehr.EhrId)).Value;
        directory.Version.ContributionUid.ShouldBe(contribution.Uid);
        directory.Folder.ShouldNotBeNull().Items.ShouldNotBeNull().ShouldHaveSingleItem().Id!.Value.ShouldBe(Referenced);
        VersionView composition = (await App.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, contribution.Versions[1].Uid.ObjectIdPart, null), CancellationToken.None)).Value;
        composition.ContributionUid.ShouldBe(contribution.Uid);
    }

    [Fact]
    public async Task GivenADirectory_WhenAContributionUpdatesItAndTheEhrStatusTogether_ThenBothCommit()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();

        ContributionView contribution = (await _directory.CommitAsync(
            ehr.EhrId,
            Version(OpenEhrTestRm.EhrStatus(), ehr.EhrStatus.Uid, OpenEhrTerms.Modification),
            Version(DirectoryHarness.Folder("with status"), directory.Uid, OpenEhrTerms.Modification))).Value;

        contribution.Versions.Select(v => v.Kind).ShouldBe([VersionedObjectKind.EhrStatus, VersionedObjectKind.Folder]);
        (await _directory.GetAsync(ehr.EhrId)).Value.Folder.ShouldNotBeNull().Name!.Value.ShouldBe("with status");
    }

    [Fact]
    public async Task GivenAnEhrWithADirectory_WhenAContributionCreatesAnotherFolder_ThenAlreadyExistsAndNothingIsStored()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        var contributionUid = Guid.NewGuid();

        OpenEhrResult<ContributionView> result = await _directory.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [Version(OpenEhrTestRm.Folder("second"), null, OpenEhrTerms.Creation), Version(OpenEhrTestRm.Composition(), null, OpenEhrTerms.Creation)],
                AuditInput.Empty,
                contributionUid),
            CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists("The EHR already has a directory."));
        (await App.Store.ExistsAsync(Tenant, contributionUid, CancellationToken.None)).ShouldBeFalse();
        (await _directory.GetAsync(ehr.EhrId)).Value.Version.Uid.Value.ShouldBe(directory.Uid.Value);
    }

    [Fact]
    public async Task GivenALogicallyDeletedDirectory_WhenAContributionCreatesAFolder_ThenAlreadyExists()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        await _directory.DeleteAsync(ehr.EhrId, directory.Uid.Value!);

        (await _directory.CommitAsync(ehr.EhrId, Version(OpenEhrTestRm.Folder(), null, OpenEhrTerms.Creation))).Problem
            .ShouldBe(new OpenEhrProblem.AlreadyExists("The EHR already has a directory."));
    }

    [Fact]
    public async Task GivenTwoFolderVersions_WhenCommitted_ThenInvalidOnceAndNothingReachesTheStore()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        EhrView other = await _directory.CreateEhrAsync();
        int commits = _directory.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> twoCreates = await _directory.CommitAsync(
            other.EhrId,
            Version(OpenEhrTestRm.Folder("one"), null, OpenEhrTerms.Creation),
            Version(OpenEhrTestRm.Composition(), null, OpenEhrTerms.Creation),
            Version(OpenEhrTestRm.Folder("two"), null, OpenEhrTerms.Creation),
            Version(OpenEhrTestRm.Folder("three"), null, OpenEhrTerms.Creation));
        OpenEhrResult<ContributionView> createAndUpdate = await _directory.CommitAsync(
            ehr.EhrId,
            Version(OpenEhrTestRm.Folder("changed"), directory.Uid, OpenEhrTerms.Modification),
            Version(OpenEhrTestRm.Folder("new"), null, OpenEhrTerms.Creation));

        twoCreates.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([OnlyOnce]);
        createAndUpdate.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([OnlyOnce]);
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _directory.GetAsync(other.EhrId)).Problem.ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory."));
    }

    [Fact]
    public async Task GivenTwoFolderVersionsForAnUnknownEhr_WhenCommitted_ThenInvalidWithTheOtherRequestErrorsBeforeTheEhrIsRead()
    {
        OpenEhrResult<ContributionView> result = await _directory.CommitAsync(
            Guid.NewGuid(),
            Version(OpenEhrTestRm.Folder("one"), null, OpenEhrTerms.Creation),
            Version(OpenEhrTestRm.Folder("two"), Guid.NewGuid(), OpenEhrTerms.Creation));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["versions[1]: A creation (change_type 249) has no preceding_version_uid.", OnlyOnce]);
    }

    [Fact]
    public async Task GivenAFolderCreateAndADatalessDeleteOfTheDirectory_WhenCommitted_ThenInvalidOnceTheDeletesKindIsKnown()
    {
        // The delete carries no FOLDER, so only its stored preceding version shows that it changes the directory too.
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        int commits = _directory.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _directory.CommitAsync(
            ehr.EhrId,
            Version(null, directory.Uid, OpenEhrTerms.Deleted),
            Version(OpenEhrTestRm.Folder("replacement"), null, OpenEhrTerms.Creation));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([OnlyOnce]);
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _directory.GetAsync(ehr.EhrId)).Value.Version.Uid.Value.ShouldBe(directory.Uid.Value);
    }

    [Fact]
    public async Task GivenAFolderVersionWhosePrecedingVersionIsAComposition_WhenCommitted_ThenTheKindsDiffer()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        VersionView composition = await App.CreateCompositionAsync(Tenant, ehr.EhrId);
        int commits = _directory.UnitOfWork.Commits.Count;
        const string KindsDiffer = "The version's content and its preceding version are of different kinds (directory, composition).";

        OpenEhrResult<ContributionView> update = await _directory.CommitAsync(
            ehr.EhrId, Version(OpenEhrTestRm.Folder(), composition.Uid, OpenEhrTerms.Modification));
        OpenEhrResult<ContributionView> delete = await _directory.CommitAsync(
            ehr.EhrId, Version(OpenEhrTestRm.Folder(), composition.Uid, OpenEhrTerms.Deleted));

        update.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([KindsDiffer]);
        delete.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([KindsDiffer]);
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await App.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, composition.Uid.ObjectIdPart, null), CancellationToken.None))
            .Value.Uid.Value.ShouldBe(composition.Uid.Value);
    }

    [Fact]
    public async Task GivenACompositionVersionWhosePrecedingVersionIsTheDirectory_WhenCommitted_ThenTheKindsDiffer()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        int commits = _directory.UnitOfWork.Commits.Count;
        const string KindsDiffer = "The version's content and its preceding version are of different kinds (composition, directory).";

        OpenEhrResult<ContributionView> update = await _directory.CommitAsync(
            ehr.EhrId, Version(OpenEhrTestRm.Composition(), directory.Uid, OpenEhrTerms.Modification));
        OpenEhrResult<ContributionView> delete = await _directory.CommitAsync(
            ehr.EhrId, Version(OpenEhrTestRm.Composition(), directory.Uid, OpenEhrTerms.Deleted));

        update.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([KindsDiffer]);
        delete.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([KindsDiffer]);
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.IsDeleted.ShouldBeFalse();
        latest.Version.Uid.Value.ShouldBe(directory.Uid.Value);
    }

    [Fact]
    public async Task GivenAFolderUpdateWhosePrecedingVersionIsAnotherEhrsDirectory_WhenCommitted_ThenNotFoundAndBothDirectoriesAreKept()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        (EhrView other, VersionView otherDirectory) = await _directory.CreateEhrWithDirectoryAsync(DirectoryHarness.Folder("other"));
        int commits = _directory.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _directory.CommitAsync(
            ehr.EhrId, Version(DirectoryHarness.Folder("changed"), otherDirectory.Uid, OpenEhrTerms.Modification));

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory with this uid."));
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _directory.GetAsync(ehr.EhrId)).Value.Version.Uid.Value.ShouldBe(directory.Uid.Value);
        (await _directory.GetAsync(other.EhrId)).Value.Version.Uid.Value.ShouldBe(otherDirectory.Uid.Value);
    }

    [Fact]
    public async Task GivenTheEhrStatus_WhenAContributionDeletesItOrUpdatesItWithAFolder_ThenTheKindsDifferAndNothingIsStored()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        int commits = _directory.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> delete = await _directory.CommitAsync(ehr.EhrId, Version(null, ehr.EhrStatus.Uid, OpenEhrTerms.Deleted));
        OpenEhrResult<ContributionView> folder = await _directory.CommitAsync(
            ehr.EhrId, Version(OpenEhrTestRm.Folder(), ehr.EhrStatus.Uid, OpenEhrTerms.Modification));

        delete.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The version's content and its preceding version are of different kinds (composition, EHR_STATUS)."]);
        folder.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The version's content and its preceding version are of different kinds (directory, EHR_STATUS)."]);
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenAFolderOverADirectoryBound_WhenAContributionCreatesOrUpdatesIt_ThenUnprocessableWithTheDirectoryRoutesTexts()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        EhrView other = await _directory.CreateEhrAsync();
        _directory.Guardrails.MaxDepth = 2;
        _directory.Guardrails.MaxItemsPerFolder = 1;
        _directory.Guardrails.MaxFolders = 3;
        Folder tooDeep = DirectoryHarness.Folder("root", DirectoryHarness.Folder("a", DirectoryHarness.Folder("b")));
        Folder tooManyItems = DirectoryHarness.Folder("root");
        tooManyItems.Items = [DirectoryHarness.Item(), DirectoryHarness.Item()];
        Folder tooManyFolders = DirectoryHarness.Folder("root", DirectoryHarness.Folder("a"), DirectoryHarness.Folder("b"), DirectoryHarness.Folder("c"));
        int commits = _directory.UnitOfWork.Commits.Count;

        (await _directory.CommitAsync(other.EhrId, Version(tooDeep, null, OpenEhrTerms.Creation))).Problem
            .ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["versions[0]: /: The directory is nested deeper than 2 folders."]);
        (await _directory.CommitAsync(other.EhrId, Version(tooManyItems, null, OpenEhrTerms.Creation))).Problem
            .ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["versions[0]: /: A folder holds more than 1 items."]);
        (await _directory.CommitAsync(ehr.EhrId, Version(tooManyFolders, directory.Uid, OpenEhrTerms.Modification))).Problem
            .ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["versions[0]: /: The directory holds more than 3 folders."]);
        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenAFolderBreakingADirectoryRule_WhenAContributionCreatesIt_ThenUnprocessableAtItsIndexPath()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder siblings = DirectoryHarness.Folder("root", DirectoryHarness.Folder("same"), DirectoryHarness.Folder("same"));

        (await _directory.CommitAsync(ehr.EhrId, Version(siblings, null, OpenEhrTerms.Creation))).Problem
            .ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe(["versions[0]: /folders[1]/name/value: Another folder of the same parent folder has this name."]);
    }

    [Fact]
    public async Task GivenAFolderWhoseUidNamesAnotherObject_WhenAContributionUpdatesTheDirectory_ThenInvalid()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        Folder folder = OpenEhrTestRm.Folder();
        folder.Uid = new HierObjectId { Value = Guid.NewGuid().ToString("D") };

        (await _directory.CommitAsync(ehr.EhrId, Version(folder, directory.Uid, OpenEhrTerms.Modification))).Problem
            .ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["versions[0]: FOLDER.uid does not name the versioned object being updated."]);
    }

    [Fact]
    public async Task GivenContentOfAnotherRmType_WhenAContributionCreatesIt_ThenInvalidNamingTheKindsAContributionCarries()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        var section = new Section { Name = new DvText { Value = "not versioned" }, ArchetypeNodeId = "at0001" };

        (await _directory.CommitAsync(ehr.EhrId, Version(section, null, OpenEhrTerms.Creation))).Problem
            .ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["versions[0]: data must be a COMPOSITION, an EHR_STATUS or a FOLDER."]);
    }

    [Fact]
    public async Task GivenAStorageWithoutTheDirectoryCapability_WhenAContributionCarriesAFolder_ThenNotSupportedBeforeAnythingIsRead()
    {
        // The harness's own contribution handler commits through a unit of work that is not an IFolderStore.
        EhrView ehr = await App.CreateEhrAsync(Tenant);
        var usedUid = Guid.NewGuid();
        (await App.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, [Version(OpenEhrTestRm.Composition(), null, OpenEhrTerms.Creation)], AuditInput.Empty, usedUid),
            CancellationToken.None)).IsSuccess.ShouldBeTrue();
        int commits = App.UnitOfWork.Commits.Count;
        var expected = new OpenEhrProblem.NotSupported(NotSupported);

        // An unknown EHR and a contribution uid already used are both store answers: 501 comes before either.
        (await App.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, Guid.NewGuid(), [Version(OpenEhrTestRm.Folder(), null, OpenEhrTerms.Creation)], AuditInput.Empty, usedUid),
            CancellationToken.None)).Problem.ShouldBe(expected);
        (await CommitThroughAppAsync(ehr.EhrId, Version(OpenEhrTestRm.Folder(), Guid.NewGuid(), OpenEhrTerms.Modification))).Problem.ShouldBe(expected);
        (await CommitThroughAppAsync(ehr.EhrId, Version(OpenEhrTestRm.Folder(), Guid.NewGuid(), OpenEhrTerms.Deleted))).Problem.ShouldBe(expected);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);

        // A contribution without FOLDER is unaffected.
        (await CommitThroughAppAsync(ehr.EhrId, Version(OpenEhrTestRm.Composition(), null, OpenEhrTerms.Creation))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAStorageWithoutTheDirectoryCapability_WhenAFolderVersionIsAlsoInvalidInput_ThenTheRequestErrorIsTheAnswer()
    {
        EhrView ehr = await App.CreateEhrAsync(Tenant);

        (await CommitThroughAppAsync(ehr.EhrId, Version(OpenEhrTestRm.Folder(), ehr.EhrStatus.Uid, OpenEhrTerms.Creation))).Problem
            .ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["versions[0]: A creation (change_type 249) has no preceding_version_uid."]);
    }

    [Fact]
    public async Task GivenAStorageWithoutTheDirectoryCapability_WhenADatalessDeleteNamesADirectoryAnotherWriterStored_ThenNotSupported()
    {
        // Only the stored preceding version shows that the delete is a FOLDER version.
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        int commits = App.UnitOfWork.Commits.Count;

        (await CommitThroughAppAsync(ehr.EhrId, Version(null, directory.Uid, OpenEhrTerms.Deleted))).Problem
            .ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));

        App.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _directory.GetAsync(ehr.EhrId)).Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAFolderCreateAndACompositionNamingAnUnknownTemplate_WhenTheStorageLacksTheDirectoryCapability_ThenNotSupportedBeforeTheTemplateCheck()
    {
        EhrView ehr = await App.CreateEhrAsync(Tenant);
        Composition composition = OpenEhrTestRm.Composition();
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = "not-provisioned" };
        int commits = App.UnitOfWork.Commits.Count;

        // Had the template been checked first, its 422 would be the answer.
        (await CommitThroughAppAsync(
            ehr.EhrId,
            Version(OpenEhrTestRm.Folder(), null, OpenEhrTerms.Creation),
            Version(composition, null, OpenEhrTerms.Creation))).Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));

        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenAUnitOfWorkWithTheDirectoryCapabilityOverAVersionedObjectStoreWithoutIt_WhenAContributionCarriesAFolder_ThenNotSupportedAndNothingIsCommitted()
    {
        // The handler and the committer judge the capability alike: a unit of work that stores directories is not enough.
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        var handler = new CommitContributionHandler(
            App.Store, new VersionedObjectsOnly(App.Store), App.Store, _directory.UnitOfWork, App.SystemIds, App.Options, App.Time,
            App.Templates, App.CodeMemberships, _directory.Guardrails);
        int commits = _directory.UnitOfWork.Commits.Count;
        var expected = new OpenEhrProblem.NotSupported(NotSupported);

        // A FOLDER the content names is refused by the handler; a dataless delete only the committer can see is refused alike.
        (await handler.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, [Version(OpenEhrTestRm.Folder(), directory.Uid, OpenEhrTerms.Modification)], AuditInput.Empty),
            CancellationToken.None)).Problem.ShouldBe(expected);
        (await handler.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, [Version(null, directory.Uid, OpenEhrTerms.Deleted)], AuditInput.Empty),
            CancellationToken.None)).Problem.ShouldBe(expected);

        _directory.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await _directory.GetAsync(ehr.EhrId)).Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAnEhrThatIsNotModifiable_WhenAContributionCreatesItsDirectory_ThenNotModifiable()
    {
        EhrView ehr = await _directory.CreateEhrAsync(OpenEhrTestRm.EhrStatus(isModifiable: false));

        (await _directory.CommitAsync(ehr.EhrId, Version(OpenEhrTestRm.Folder(), null, OpenEhrTerms.Creation))).Problem
            .ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        (await _directory.GetAsync(ehr.EhrId)).Problem.ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory."));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAFolderCreateAndACompositionUpdateMadeStaleBeforeTheCommit_WhenCommitted_ThenVersionConflictAndNothingOfTheContributionIsStored(bool folderFirst)
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        VersionView composition = await App.CreateCompositionAsync(Tenant, ehr.EhrId, "Existing");
        var compositionUid = Guid.Parse(composition.Uid.ObjectIdPart);
        App.Time.Advance(TimeSpan.FromMinutes(2));
        DateTimeOffset competingTime = composition.TimeCommitted.AddMinutes(1);
        ContributionWrite competing = OpenEhrTestWrites.Contribution(
            ehr.EhrId,
            competingTime,
            [OpenEhrTestWrites.UpdateCompositionVersion(compositionUid, 2, competingTime, "Competing", composition.Uid)]);
        _directory.UnitOfWork.BeforeNextCommit = async () =>
            (await App.Store.CommitAsync(Tenant, competing, null, CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
        var contributionUid = Guid.NewGuid();
        ContributionVersionInput folder = Version(OpenEhrTestRm.Folder("never"), null, OpenEhrTerms.Creation);
        ContributionVersionInput update = Version(OpenEhrTestRm.Composition("Never"), composition.Uid, OpenEhrTerms.Modification);

        OpenEhrResult<ContributionView> result = await _directory.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, folderFirst ? [folder, update] : [update, folder], AuditInput.Empty, contributionUid),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(competing.Versions[0].Uid.Value);
        await AssertNothingOfTheContributionIsStoredAsync(ehr.EhrId, contributionUid);
        VersionView latest = (await App.GetComposition.HandleAsync(new GetCompositionQuery(Tenant, ehr.EhrId, composition.Uid.ObjectIdPart, null), CancellationToken.None))
            .Value;
        latest.Uid.Value.ShouldBe(competing.Versions[0].Uid.Value);
        latest.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Competing");
        (await App.Store.GetVersionsAsync(Tenant, ehr.EhrId, compositionUid, CancellationToken.None)).Select(v => v.Version).ShouldBe([1, 2]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAFolderCreateAndACompositionCreateWhileADirectoryIsCreatedBeforeTheCommit_WhenCommitted_ThenAlreadyExistsAndTheCompositionIsNotStored(bool folderFirst)
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        App.Time.Advance(TimeSpan.FromMinutes(1));
        var competingDirectoryUid = Guid.NewGuid();
        ContributionWrite competing = OpenEhrTestWrites.CreateFolder(ehr.EhrId, competingDirectoryUid, App.Time.GetUtcNow(), "competing");
        _directory.UnitOfWork.BeforeNextCommit = async () =>
            (await App.Store.CommitAsync(Tenant, competing, null, CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
        var contributionUid = Guid.NewGuid();
        ContributionVersionInput folder = Version(OpenEhrTestRm.Folder("never"), null, OpenEhrTerms.Creation);
        ContributionVersionInput create = Version(OpenEhrTestRm.Composition("Never"), null, OpenEhrTerms.Creation);

        OpenEhrResult<ContributionView> result = await _directory.CommitContribution.HandleAsync(
            new CommitContributionCommand(Tenant, ehr.EhrId, folderFirst ? [folder, create] : [create, folder], AuditInput.Empty, contributionUid),
            CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists("The EHR already has a directory."));
        ContributionWrite attempted = _directory.UnitOfWork.Commits[^1];
        attempted.Uid.ShouldBe(contributionUid);
        (await App.Store.GetDirectoryUidAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBe(competingDirectoryUid);
        (await App.Store.GetVersionsAsync(Tenant, ehr.EhrId, competingDirectoryUid, CancellationToken.None)).ShouldHaveSingleItem();
        (await _directory.GetAsync(ehr.EhrId)).Value.Folder.ShouldNotBeNull().Name!.Value.ShouldBe("competing");
        Guid refusedFolder = attempted.Versions.Single(v => v.Kind == VersionedObjectKind.Folder).VersionedObjectUid;
        (await App.Store.GetVersionedObjectAsync(Tenant, ehr.EhrId, refusedFolder, CancellationToken.None)).ShouldBeNull();
        Guid refusedComposition = attempted.Versions.Single(v => v.Kind == VersionedObjectKind.Composition).VersionedObjectUid;
        (await App.GetComposition.HandleAsync(
            new GetCompositionQuery(Tenant, ehr.EhrId, refusedComposition.ToString("D"), null), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await App.GetContribution.HandleAsync(new GetContributionQuery(Tenant, ehr.EhrId, contributionUid), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    private async Task AssertNothingOfTheContributionIsStoredAsync(Guid ehrId, Guid contributionUid)
    {
        ContributionWrite attempted = _directory.UnitOfWork.Commits[^1];
        attempted.Uid.ShouldBe(contributionUid);
        (await App.Store.GetDirectoryUidAsync(Tenant, ehrId, CancellationToken.None)).ShouldBeNull();
        (await _directory.GetAsync(ehrId)).Problem.ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory."));
        Guid refusedFolder = attempted.Versions.Single(v => v.Kind == VersionedObjectKind.Folder).VersionedObjectUid;
        (await App.Store.GetVersionedObjectAsync(Tenant, ehrId, refusedFolder, CancellationToken.None)).ShouldBeNull();
        (await App.Store.GetVersionsAsync(Tenant, ehrId, refusedFolder, CancellationToken.None)).ShouldBeEmpty();
        (await App.GetContribution.HandleAsync(new GetContributionQuery(Tenant, ehrId, contributionUid), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
    }

    private static ContributionVersionInput Version(Locatable? data, ObjectVersionId? preceding, string changeType) =>
        new(data, preceding, ApplicationHarness.ChangeType(changeType));

    private static ContributionVersionInput Version(Locatable? data, Guid preceding, string changeType) =>
        Version(data, OpenEhrTestRm.VersionId(preceding, 1, ApplicationHarness.SystemIdA), changeType);

    private Task<OpenEhrResult<ContributionView>> CommitThroughAppAsync(Guid ehrId, params ContributionVersionInput[] versions) =>
        App.CommitContribution.HandleAsync(new CommitContributionCommand(Tenant, ehrId, versions, AuditInput.Empty), CancellationToken.None);

    // Reads through another store but is not itself an IFolderStore, as a decorator over a directory-capable store would be.
    private sealed class VersionedObjectsOnly(IVersionedObjectStore inner) : IVersionedObjectStore
    {
        public Task<VersionedObjectRecord?> GetVersionedObjectAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
            inner.GetVersionedObjectAsync(tenantId, ehrId, uid, cancellationToken);

        public Task<VersionRecord?> GetLatestVersionAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
            inner.GetLatestVersionAsync(tenantId, ehrId, uid, cancellationToken);

        public Task<VersionRecord?> GetVersionAsync(TenantId tenantId, Guid ehrId, ObjectVersionId versionUid, CancellationToken cancellationToken) =>
            inner.GetVersionAsync(tenantId, ehrId, versionUid, cancellationToken);

        public Task<VersionRecord?> GetVersionAtTimeAsync(
            TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken) =>
            inner.GetVersionAtTimeAsync(tenantId, ehrId, uid, time, cancellationToken);

        public Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
            inner.GetVersionsAsync(tenantId, ehrId, uid, cancellationToken);
    }
}
