// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The directory capability: a storage whose versioned object store is not an <see cref="IFolderStore"/> answers every
/// directory request 501 with one fixed sentence before reading anything, a unit of work that is not one refuses the writes
/// alike, and the committer never hands a FOLDER version to a unit of work that cannot store it.
/// </summary>
public sealed class DirectoryCapabilityTests
{
    private const string NotSupported = "This server's storage does not support the EHR directory.";
    private static readonly TenantId Tenant = DirectoryHarness.Tenant;

    private readonly ApplicationHarness _app = new();
    private readonly IEhrStore _ehrs = Substitute.For<IEhrStore>();
    private readonly IVersionedObjectStore _versionedObjects = Substitute.For<IVersionedObjectStore>();
    private readonly IOpenEhrUnitOfWork _unitOfWork = Substitute.For<IOpenEhrUnitOfWork>();

    [Fact]
    public async Task GivenAStorageWithoutTheDirectoryCapability_WhenAnyRequestIsHandled_ThenNotSupportedAndNothingIsRead()
    {
        // Every input is invalid, so the answer shows the capability is checked before the request is read.
        var ehrId = Guid.NewGuid();
        var expected = new OpenEhrProblem.NotSupported(NotSupported);

        (await CreateHandler(_versionedObjects, _unitOfWork).HandleAsync(
            new CreateDirectoryCommand(Tenant, ehrId, null!, null!), CancellationToken.None)).Problem.ShouldBe(expected);
        (await UpdateHandler(_versionedObjects, _unitOfWork).HandleAsync(
            new UpdateDirectoryCommand(Tenant, ehrId, null!, null!, null!), CancellationToken.None)).Problem.ShouldBe(expected);
        (await DeleteHandler(_versionedObjects, _unitOfWork).HandleAsync(
            new DeleteDirectoryCommand(Tenant, ehrId, null!, null!), CancellationToken.None)).Problem.ShouldBe(expected);
        (await new GetDirectoryHandler(_ehrs, _versionedObjects).HandleAsync(
            new GetDirectoryQuery(Tenant, ehrId, "not a uid", DateTimeOffset.UtcNow, "x"), CancellationToken.None)).Problem.ShouldBe(expected);

        _ehrs.ReceivedCalls().ShouldBeEmpty();
        _versionedObjects.ReceivedCalls().ShouldBeEmpty();
        _unitOfWork.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenADirectoryStoreButAUnitOfWorkWithoutTheCapability_WhenHandled_ThenWritesAreNotSupportedAndReadsWork()
    {
        var directory = new DirectoryHarness();
        (EhrView ehr, VersionView created) = await directory.CreateEhrWithDirectoryAsync();
        var expected = new OpenEhrProblem.NotSupported(NotSupported);
        IOpenEhrUnitOfWork recording = directory.App.UnitOfWork;
        int commitsBefore = directory.App.UnitOfWork.Commits.Count;

        (await CreateHandler(directory.App.Store, recording, directory.App).HandleAsync(
            new CreateDirectoryCommand(Tenant, ehr.EhrId, OpenEhrTestRm.Folder(), AuditInput.Empty), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await UpdateHandler(directory.App.Store, recording, directory.App).HandleAsync(
            new UpdateDirectoryCommand(Tenant, ehr.EhrId, created.Uid.Value!, OpenEhrTestRm.Folder(), AuditInput.Empty), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await DeleteHandler(directory.App.Store, recording, directory.App).HandleAsync(
            new DeleteDirectoryCommand(Tenant, ehr.EhrId, created.Uid.Value!, AuditInput.Empty), CancellationToken.None))
            .Problem.ShouldBe(expected);

        directory.App.UnitOfWork.Commits.Count.ShouldBe(commitsBefore);
        (await directory.GetAsync(ehr.EhrId)).Value.Version.Uid.Value.ShouldBe(created.Uid.Value);
    }

    [Fact]
    public async Task GivenAFolderPlanAndAUnitOfWorkWithoutTheCapability_WhenCommitted_ThenTheCommitterThrowsBeforeReadingAnything()
    {
        var committer = new ContributionCommitter(_ehrs, _versionedObjects, _unitOfWork, _app.Options, _app.Time);
        OpenEhrResult<VersionPlan> plan = VersionPlan.NewFolder(
            OpenEhrTestRm.Folder(), AuditInput.Empty, new DirectoryRules(new DirectoryGuardrailOptions()));

        await Should.ThrowAsync<InvalidOperationException>(
            () => committer.CommitVersionAsync(Tenant, ApplicationHarness.SystemIdA, Guid.NewGuid(), plan, CancellationToken.None));

        _ehrs.ReceivedCalls().ShouldBeEmpty();
        _unitOfWork.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAFolderPlanForANewEhrOrAnIngestion_WhenCommitted_ThenTheCommitterThrowsAndTheUnitOfWorkIsNeverCalled()
    {
        // The new-EHR and ingestion paths take an EHR_STATUS and a COMPOSITION only. A unit of work that stores directories
        // would otherwise take a FOLDER planned as either, bypassing the directory requests.
        IFolderStore folderUnitOfWork = Substitute.For<IFolderStore>();
        var committer = new ContributionCommitter(_ehrs, _versionedObjects, folderUnitOfWork, _app.Options, _app.Time);
        VersionPlan folder = VersionPlan.NewFolder(
            OpenEhrTestRm.Folder(), AuditInput.Empty, new DirectoryRules(new DirectoryGuardrailOptions())).Value;
        VersionPlan status = VersionPlan.NewEhrStatus(OpenEhrTestRm.EhrStatus(), AuditInput.Empty).Value;
        SubjectLinkIdentity link = OpenEhrTestRm.LinkOf(new SubjectKey("test-ns", "subject"));

        (await Should.ThrowAsync<ArgumentException>(() => committer.CreateEhrAsync(
            Tenant, ApplicationHarness.SystemIdA, Guid.NewGuid(), folder, CancellationToken.None))).ParamName.ShouldBe("statusPlan");
        (await Should.ThrowAsync<ArgumentException>(() => committer.CommitIngestionAsync(
            Tenant, ApplicationHarness.SystemIdA, Guid.NewGuid(), link, status, folder, null, null, null, CancellationToken.None)))
            .ParamName.ShouldBe("composition");
        (await Should.ThrowAsync<ArgumentException>(() => committer.CommitIngestionAsync(
            Tenant, ApplicationHarness.SystemIdA, Guid.NewGuid(), link, null, folder, null, null, null, CancellationToken.None)))
            .ParamName.ShouldBe("composition");

        folderUnitOfWork.ReceivedCalls().ShouldBeEmpty();
        _ehrs.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAFolderUpdateWithoutItsDirectory_WhenCommitted_ThenTheCommitterThrowsRatherThanTargetTheEhrStatus()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var committer = new ContributionCommitter(_app.Store, _app.Store, _app.Store, _app.Options, _app.Time);
        OpenEhrResult<VersionPlan> plan = VersionPlan.FolderUpdate(
            null, ehr.EhrStatus.Uid, OpenEhrTestRm.Folder(), AuditInput.Empty, new DirectoryRules(new DirectoryGuardrailOptions()));

        await Should.ThrowAsync<InvalidOperationException>(
            () => committer.CommitVersionAsync(Tenant, ApplicationHarness.SystemIdA, ehr.EhrId, plan, CancellationToken.None));

        (await _app.GetEhrStatus.HandleAsync(new GetEhrStatusQuery(Tenant, ehr.EhrId, null, null), CancellationToken.None))
            .Value.Uid.TrunkVersion.ShouldBe(1);
    }

    private CreateDirectoryHandler CreateHandler(IVersionedObjectStore versionedObjects, IOpenEhrUnitOfWork unitOfWork, ApplicationHarness? app = null) =>
        new(app?.Store ?? _ehrs, versionedObjects, unitOfWork, _app.SystemIds, _app.Options, _app.Time, new DirectoryGuardrailOptions());

    private UpdateDirectoryHandler UpdateHandler(IVersionedObjectStore versionedObjects, IOpenEhrUnitOfWork unitOfWork, ApplicationHarness? app = null) =>
        new(app?.Store ?? _ehrs, versionedObjects, unitOfWork, _app.SystemIds, _app.Options, _app.Time, new DirectoryGuardrailOptions());

    private DeleteDirectoryHandler DeleteHandler(IVersionedObjectStore versionedObjects, IOpenEhrUnitOfWork unitOfWork, ApplicationHarness? app = null) =>
        new(app?.Store ?? _ehrs, versionedObjects, unitOfWork, _app.SystemIds, _app.Options, _app.Time);
}
