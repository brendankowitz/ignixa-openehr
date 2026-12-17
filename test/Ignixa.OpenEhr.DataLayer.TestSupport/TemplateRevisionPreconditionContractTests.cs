// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the template revision precondition of a contribution (<see cref="ContributionWrite.ExpectedTemplates"/>):
/// a commit that states it applies only while every stated template's stored text still has the stated revision
/// (<see cref="TemplateRevision.Of"/>), and otherwise returns <see cref="CommitResult.TemplateChanged"/> with nothing
/// applied, the ingestion write included, checked after every other precondition. A DataLayer subscribes (subclasses this
/// suite) once its store enforces it; a subscribing store's unit of work declares <see cref="IEnforcesTemplateRevisions"/>,
/// which this suite checks, and its template store implements <see cref="ITemplateLifecycle"/>, which the suite uses to
/// change templates (the application relies on the two together). A DataLayer whose store does neither does not subclass
/// it, and runs none of these tests rather than passing them vacuously (xUnit 2 has no runtime skip).
/// </summary>
public abstract class TemplateRevisionPreconditionContractTests : OpenEhrStoreContractTestBase
{
    private const string Vitals = "vitals";
    private const string Labs = "labs";
    private const string VitalsText = "<vitals/>";
    private const string LabsText = "<labs/>";

    [Fact]
    public async Task GivenAStoreThatEnforcesTemplateRevisions_WhenItsUnitOfWorkIsInspected_ThenItDeclaresIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        stores.UnitOfWork.ShouldBeAssignableTo<IEnforcesTemplateRevisions>();
        stores.TemplateRevisions.ShouldNotBeNull().ShouldBeSameAs(stores.UnitOfWork);
    }

    [Fact]
    public async Task GivenTheStatedRevisionIsTheStoredTextsRevision_WhenCommitted_ThenItIsCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, Expecting(Create(ehr, compositionUid, Vitals), (Vitals, VitalsText)));

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTheTemplateWasReplacedAfterTheWriterValidated_WhenCommitted_ThenTemplateChangedAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite planned = Expecting(Create(ehr, compositionUid, Vitals), (Vitals, VitalsText));
        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(Vitals, "<vitals version=\"2\"/>"), CancellationToken.None))
            .ShouldBeOfType<TemplateChangeResult.Replaced>();

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, planned, TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(10)), CancellationToken.None);

        result.ShouldBe(new CommitResult.TemplateChanged(Vitals));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, planned, compositionUid, receipt);
    }

    [Fact]
    public async Task GivenTheTemplateWasDeletedAfterTheWriterValidated_WhenCommitted_ThenTemplateChangedAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        ContributionWrite planned = Expecting(Create(ehr, compositionUid, Vitals), (Vitals, VitalsText));
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, planned, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.TemplateChanged(Vitals));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, planned, compositionUid, receipt: null);
    }

    [Fact]
    public async Task GivenTheTemplateWasDeletedAndAddedAgainWithTheSameText_WhenCommitted_ThenItIsCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        ContributionWrite planned = Expecting(Create(ehr, compositionUid, Vitals), (Vitals, VitalsText));
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();
        (await stores.Templates.AddAsync(Tenant1, Template(Vitals, VitalsText, minutes: 5), CancellationToken.None)).ShouldBeTrue();

        await CommitAsync(stores, Tenant1, planned);

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenAContributionOfTwoTemplatesOneOfWhichChanged_WhenCommitted_ThenTemplateChangedNamesItAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        await AddAsync(stores, Tenant1, Labs, LabsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var vitalsUid = Guid.NewGuid();
        var labsUid = Guid.NewGuid();
        ContributionWrite planned = Expecting(
            TestWrites.Contribution(
                ehr.EhrId,
                TestRm.At(1),
                [
                    TestWrites.CreateCompositionVersion(vitalsUid, TestRm.At(1), templateId: Vitals),
                    TestWrites.CreateCompositionVersion(labsUid, TestRm.At(1), templateId: Labs),
                ]),
            (Vitals, VitalsText),
            (Labs, LabsText));
        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(Labs, "<labs version=\"2\"/>"), CancellationToken.None))
            .ShouldBeOfType<TemplateChangeResult.Replaced>();

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, planned, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.TemplateChanged(Labs));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, planned, vitalsUid, receipt: null);
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, labsUid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAStatedTemplateNoCompositionOfTheContributionNames_WhenItChanged_ThenTemplateChanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        await AddAsync(stores, Tenant1, Labs, LabsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        ContributionWrite planned = Expecting(Create(ehr, Guid.NewGuid(), Vitals), (Vitals, VitalsText), (Labs, "<labs version=\"0\"/>"));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, planned, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.TemplateChanged(Labs));
    }

    [Fact]
    public async Task GivenACompositionWhoseTemplateIsNotStated_WhenCommittedWithAStatedMap_ThenItThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        await AddAsync(stores, Tenant1, Labs, LabsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var vitalsUid = Guid.NewGuid();
        var labsUid = Guid.NewGuid();
        ContributionWrite planned = Expecting(
            TestWrites.Contribution(
                ehr.EhrId,
                TestRm.At(1),
                [
                    TestWrites.CreateCompositionVersion(vitalsUid, TestRm.At(1), templateId: Vitals),
                    TestWrites.CreateCompositionVersion(labsUid, TestRm.At(1), templateId: Labs),
                ]),
            (Vitals, VitalsText));

        await Should.ThrowAsync<ArgumentException>(() => stores.UnitOfWork.CommitAsync(Tenant1, planned, null, CancellationToken.None));

        await AssertNothingAppliedAsync(stores, ehr.EhrId, planned, vitalsUid, receipt: null);
    }

    [Fact]
    public async Task GivenACompositionNamingAnIdThatDiffersOrdinallyFromTheStatedOne_WhenCommitted_ThenItThrowsArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        ContributionWrite planned = Expecting(Create(ehr, Guid.NewGuid(), "vitals "), (Vitals, VitalsText));

        await Should.ThrowAsync<ArgumentException>(() => stores.UnitOfWork.CommitAsync(Tenant1, planned, null, CancellationToken.None));
    }

    [Fact]
    public async Task GivenAStatedMapAndAMissingPreconditionThatFailsToo_WhenCommitted_ThenTheArgumentExceptionComesFirst()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);

        // The EHR does not exist either: the programmer error is answered before any precondition.
        ContributionWrite planned = Expecting(
            TestWrites.CreateComposition(Guid.NewGuid(), Guid.NewGuid(), TestRm.At(1), templateId: Labs), (Vitals, VitalsText));

        await Should.ThrowAsync<ArgumentException>(() => stores.UnitOfWork.CommitAsync(Tenant1, planned, null, CancellationToken.None));
    }

    [Fact]
    public async Task GivenAStaleTemplateAndAStalePrecedingVersion_WhenCommitted_ThenTheVersionConflictIsAnswered()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, Expecting(Create(ehr, compositionUid, Vitals), (Vitals, VitalsText)));
        await CommitAsync(stores, Tenant1, Expecting(TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2), templateId: Vitals), (Vitals, VitalsText)));

        // Planned against version 1, and against a revision the template no longer has.
        ContributionWrite stale = Expecting(
            TestWrites.Contribution(
                ehr.EhrId,
                TestRm.At(3),
                [TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(3), expectedPreceding: TestRm.VersionId(compositionUid, 1), templateId: Vitals)]),
            (Vitals, "<vitals version=\"0\"/>"));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, stale, null, CancellationToken.None);

        CommitResult.VersionConflict conflict = result.ShouldBeOfType<CommitResult.VersionConflict>();
        conflict.VersionedObjectUid.ShouldBe(compositionUid);
        conflict.LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 2));
    }

    [Fact]
    public async Task GivenAStaleTemplateAndAnEhrThatIsNotModifiable_WhenCommitted_ThenEhrNotModifiableIsAnswered()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, isModifiable: false);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, Expecting(Create(ehr, Guid.NewGuid(), Vitals), (Vitals, "<vitals version=\"0\"/>")), null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotModifiable(ehr.EhrId));
    }

    [Fact]
    public async Task GivenAStaleTemplateAndAReceiptAlreadyCommitted_WhenCommitted_ThenReceiptAlreadyCommittedIsAnswered()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        SourceVersionKey receipt = TestWrites.SourceVersion();
        var first = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, Expecting(Create(ehr, first, Vitals), (Vitals, VitalsText)), TestWrites.Ingestion(receipt, ehr.EhrId, first));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            Expecting(Create(ehr, Guid.NewGuid(), Vitals), (Vitals, "<vitals version=\"0\"/>")),
            TestWrites.Ingestion(receipt),
            CancellationToken.None);

        result.ShouldBe(new CommitResult.ReceiptAlreadyCommitted(receipt));
    }

    [Fact]
    public async Task GivenAStaleTemplateAndAnAssociationThatChanged_WhenCommitted_ThenAssociationConflictIsAnswered()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        IngestionWrite ingestion = TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid);
        IngestionWrite expectingAnAssociation = new(receipt, ingestion.Association, checkpoint: null)
        {
            ExpectedAssociation = new AssociationPrecondition(ingestion.Association),
        };

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, Expecting(Create(ehr, compositionUid, Vitals), (Vitals, "<vitals version=\"0\"/>")), expectingAnAssociation, CancellationToken.None);

        result.ShouldBe(new CommitResult.AssociationConflict(null));
    }

    [Fact]
    public async Task GivenNoStatedMap_WhenTheTemplateChangedOrIsUnknown_ThenTheCommitIsNotChecked()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(Vitals, "<vitals version=\"2\"/>"), CancellationToken.None))
            .ShouldBeOfType<TemplateChangeResult.Replaced>();

        await CommitAsync(stores, Tenant1, Create(ehr, Guid.NewGuid(), Vitals));
        await CommitAsync(stores, Tenant1, Create(ehr, Guid.NewGuid(), "unknown"));
    }

    [Fact]
    public async Task GivenAnEmptyStatedMap_WhenAContributionWithoutCompositionContentIsCommitted_ThenItIsCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, Expecting(Create(ehr, compositionUid, Vitals), (Vitals, VitalsText)));

        await CommitAsync(stores, Tenant1, Expecting(TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2))));
        await CommitAsync(stores, Tenant1, Expecting(TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, null, TestRm.At(3))));
    }

    [Fact]
    public async Task GivenTheStatedTemplateOnlyInTheOtherTenant_WhenCommitted_ThenTemplateChanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant2, Vitals, VitalsText);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, Expecting(Create(ehr, Guid.NewGuid(), Vitals), (Vitals, VitalsText)), null, CancellationToken.None);

        result.ShouldBe(new CommitResult.TemplateChanged(Vitals));
    }

    private static ITemplateLifecycle Lifecycle(OpenEhrStoreSet stores) => stores.TemplateLifecycle.ShouldNotBeNull();

    private static TemplateRecord Template(string templateId, string optXml, int minutes = 0) =>
        new(templateId, optXml, "Concept", null, TestRm.At(minutes));

    private static async Task AddAsync(OpenEhrStoreSet stores, TenantId tenantId, string templateId, string optXml) =>
        (await stores.Templates.AddAsync(tenantId, Template(templateId, optXml), CancellationToken.None)).ShouldBeTrue();

    private static ContributionWrite Create(EhrIds ehr, Guid compositionUid, string templateId) =>
        TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1), templateId: templateId);

    private static ContributionWrite Expecting(ContributionWrite write, params (string TemplateId, string OptXml)[] templates) =>
        write with { ExpectedTemplates = templates.ToDictionary(t => t.TemplateId, t => TemplateRevision.Of(t.OptXml), StringComparer.Ordinal) };

    private async Task AssertNothingAppliedAsync(
        OpenEhrStoreSet stores, Guid ehrId, ContributionWrite planned, Guid compositionUid, SourceVersionKey? receipt)
    {
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.ExistsAsync(Tenant1, planned.Uid, CancellationToken.None)).ShouldBeFalse();
        if (receipt is not null)
        {
            (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
            (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None)).ShouldBeNull();
            (await stores.Ingestion.GetCheckpointAsync(Tenant1, receipt.Resource.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
        }
    }
}
