// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerSubjectLinkPreconditionContractTests(SqlServerContractDatabase database)
    : SubjectLinkPreconditionContractTests
{
    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();

    [Theory]
    [InlineData("TEST-NS", "subject-a")]
    [InlineData("test-ns", "subject-a ")]
    public async Task GivenAnExistingLink_WhenExpectedSubjectDiffersOrdinally_ThenTheLinkDoesNotMatch(
        string expectedNamespace, string expectedId)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)) with
        {
            ExpectedSubject = new SubjectKey(expectedNamespace, expectedId),
        };

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
    }

    [Fact]
    public async Task GivenAContributionThatWouldRelinkAnEhr_WhenItExpectsTheNewSubject_ThenTheCurrentLinkStillDecides()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        ContributionWrite write = TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectB, TestRm.At(1)) with
        {
            ExpectedSubject = SubjectB,
        };

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
    }

    [Fact]
    public async Task GivenAMismatchedSubjectAndReusedContributionUid_WhenCommitted_ThenSubjectLinkMismatchWins()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        CommitResult.Committed first = await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, Guid.NewGuid());
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(Guid.NewGuid(), TestRm.At(2))],
            uid: first.Contribution.Uid) with
        {
            ExpectedSubject = SubjectB,
        };

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
    }
}
