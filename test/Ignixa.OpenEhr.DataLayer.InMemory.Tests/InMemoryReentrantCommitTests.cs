// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>
/// The in-memory store reads the caller's objects only while it captures them, before any precondition is checked. Its
/// tenant lock is reentrant on the committing thread, so a caller object whose enumeration commits to the same store is
/// the sharpest probe of that: whatever the nested commit changes must be seen by the outer commit's checks.
/// </summary>
public sealed class InMemoryReentrantCommitTests
{
    [Fact]
    public async Task GivenContributionAuditWhoseEnumerationCommitsTheSameUpdate_WhenCommitted_ThenTheOuterCommitConflictsAndVersionsStaySequential()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        TenantId tenant = stores.Tenant1;
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await stores.UnitOfWork.CommitAsync(
            tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)), null, CancellationToken.None);
        await stores.UnitOfWork.CommitAsync(
            tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)), null, CancellationToken.None);
        Task<CommitResult>? nested = null;
        var identifiers = new ReentrantIdentifierList(
            [new DvIdentifier { Id = "committer-1" }],
            () => nested = stores.UnitOfWork.CommitAsync(
                tenant, TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(2), "nested"), null, CancellationToken.None));
        AuditDetails audit = TestRm.Audit(TestRm.At(3));
        audit.Committer = new PartyIdentified { Name = "Outer committer", Identifiers = identifiers };
        var outer = new ContributionWrite(
            Guid.NewGuid(),
            ehrId,
            audit,
            TestRm.At(3),
            [TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(3), "outer")]);

        CommitResult outerResult = await stores.UnitOfWork.CommitAsync(tenant, outer, null, CancellationToken.None);

        identifiers.Enumerations.ShouldBeGreaterThan(0);
        (await nested.ShouldNotBeNull()).ShouldBeOfType<CommitResult.Committed>();
        CommitResult.VersionConflict conflict = outerResult.ShouldBeOfType<CommitResult.VersionConflict>();
        conflict.VersionedObjectUid.ShouldBe(compositionUid);
        conflict.LatestVersionUid.Value.ShouldBe(TestRm.VersionId(compositionUid, 2).Value);
        IReadOnlyList<VersionRecord> versions = await stores.VersionedObjects.GetVersionsAsync(
            tenant, ehrId, compositionUid, CancellationToken.None);
        versions.Select(v => v.Version).ShouldBe([1, 2]);
        versions[^1].Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("nested");
        (await stores.Contributions.ExistsAsync(tenant, outer.Uid, CancellationToken.None)).ShouldBeFalse();
    }
}
