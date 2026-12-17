// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the optional <see cref="ITemplateLifecycle"/> port, which a store implements alongside
/// <see cref="ITemplateStore"/>: a template is replaced or deleted only while no COMPOSITION version stored in the tenant
/// (in any EHR, at any point of its history) names it and no owner protects it (<see cref="ITemplateLifecycle.ProtectAsync"/>:
/// an atomic, idempotent replacement of the owner's protected set, refused as a whole when a template is missing or of
/// another revision; <see cref="ITemplateLifecycle.ProvisionAsync"/>: an atomic add-and-reserve that only grows the set and
/// never claims a template of another revision), and a replacement by the stored text itself writes nothing
/// (<see cref="TemplateChangeResult.Unchanged"/>, referenced or not). A DataLayer subscribes (subclasses this suite) once its store
/// implements the port, and every test then fails if it does not. A DataLayer whose store lacks the port does not subclass
/// it, so it runs none of these tests rather than passing them vacuously (xUnit 2 has no runtime skip); the application
/// then refuses to replace or delete templates.
/// </summary>
public abstract class TemplateLifecycleContractTests : OpenEhrStoreContractTestBase
{
    private const string Vitals = "vitals";
    private const string Other = "other";
    private const string Owner = "fhir-connect";
    private const string SecondOwner = "second-owner";

    // Each race test runs this many independent races (a fresh template id and owner each), so an unserialised store is
    // caught by at least one interleaving rather than by luck.
    private const int RaceIterations = 50;

    // The growth, in SpinWait iterations, of the start offset between the two sides of successive races (see RaceAsync).
    private const int RaceOffsetStep = 400;

    [Fact]
    public async Task GivenAnUnreferencedTemplate_WhenReplaced_ThenThePreviousIsReturnedAndEveryReadReturnsTheReplacement()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>", minutes: 1);
        TemplateRecord replacement = new(Vitals, "<replacement/>", "Vitals 2", "openEHR-EHR-COMPOSITION.vitals.v2", TestRm.At(2));
        await AddAsync(stores, Tenant1, original);

        TemplateChangeResult result = await Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None);

        result.ShouldBe(new TemplateChangeResult.Replaced(original));
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(replacement);
        (await stores.Templates.ListAsync(Tenant1, CancellationToken.None)).ShouldBe([replacement]);
        if (stores.TemplateSummaries is { } summaries)
        {
            (await summaries.ListSummariesAsync(Tenant1, CancellationToken.None)).ShouldBe([TemplateSummary.From(replacement)]);
        }
    }

    [Fact]
    public async Task GivenAnUnreferencedTemplate_WhenReplacedByItsOwnText_ThenUnchangedWithTheStoredTemplateAndNothingIsWritten()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>", minutes: 1);
        await AddAsync(stores, Tenant1, original);

        // The same text with another timestamp and metadata: the text alone decides, and the stored record is kept whole.
        TemplateChangeResult result = await Lifecycle(stores).ReplaceAsync(
            Tenant1, new TemplateRecord(Vitals, "<original/>", "Other concept", null, TestRm.At(5)), CancellationToken.None);

        result.ShouldBe(new TemplateChangeResult.Unchanged(original));
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(original);
    }

    [Fact]
    public async Task GivenATemplateAStoredCompositionNames_WhenReplacedByItsOwnText_ThenUnchangedIsAnsweredBeforeReferenced()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1), templateId: Vitals));

        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(Vitals, "<original/>", minutes: 5), CancellationToken.None))
            .ShouldBe(new TemplateChangeResult.Unchanged(original));
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(original);
    }

    [Theory]
    [InlineData("<original/> ")]
    [InlineData("<Original/>")]
    [InlineData("\uFEFF<original/>")]
    public async Task GivenAnUnreferencedTemplate_WhenReplacedByTextThatDiffersOrdinally_ThenReplaced(string text)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);
        TemplateRecord replacement = Template(Vitals, text, minutes: 5);

        (await Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Replaced(original));
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(replacement);
    }

    [Fact]
    public async Task GivenAnUnreferencedTemplate_WhenDeleted_ThenThePreviousIsReturnedItIsGoneAndItsIdCanBeAddedAgain()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        TemplateRecord kept = Template(Other, "<other/>");
        await AddAsync(stores, Tenant1, original);
        await AddAsync(stores, Tenant1, kept);

        TemplateChangeResult result = await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None);

        result.ShouldBe(new TemplateChangeResult.Deleted(original));
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBeNull();
        (await stores.Templates.ListAsync(Tenant1, CancellationToken.None)).ShouldBe([kept]);
        if (stores.TemplateSummaries is { } summaries)
        {
            (await summaries.ListSummariesAsync(Tenant1, CancellationToken.None)).ShouldBe([TemplateSummary.From(kept)]);
        }

        TemplateRecord again = Template(Vitals, "<again/>");
        (await stores.Templates.AddAsync(Tenant1, again, CancellationToken.None)).ShouldBeTrue();
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(again);
    }

    [Fact]
    public async Task GivenNoSuchTemplate_WhenReplacedOrDeleted_ThenNotFoundAndNothingIsStored()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        ITemplateLifecycle lifecycle = Lifecycle(stores);

        (await lifecycle.ReplaceAsync(Tenant1, Template(Vitals, "<new/>"), CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());
        (await lifecycle.DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());

        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBeNull();
        (await stores.Templates.ListAsync(Tenant1, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateTheLatestVersionOfAStoredCompositionNames_WhenReplacedOrDeleted_ThenReferencedAndItIsKept()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1), templateId: Vitals));

        await AssertReferencedAsync(stores, Tenant1, original);
    }

    [Fact]
    public async Task GivenATemplateOnlyAnOlderVersionOfACompositionNames_WhenReplacedOrDeleted_ThenReferenced()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        TemplateRecord other = Template(Other, "<other/>");
        await AddAsync(stores, Tenant1, original);
        await AddAsync(stores, Tenant1, other);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1), templateId: Vitals));

        // The composition moves to another template; its first version still names the original.
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2), templateId: Other));

        await AssertReferencedAsync(stores, Tenant1, original);
        await AssertReferencedAsync(stores, Tenant1, other);
    }

    [Fact]
    public async Task GivenATemplateALogicallyDeletedCompositionNamed_WhenReplacedOrDeleted_ThenReferenced()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1), templateId: Vitals));
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));

        await AssertReferencedAsync(stores, Tenant1, original);
    }

    [Fact]
    public async Task GivenATemplateACompositionInAnotherEhrOfTheTenantNames_WhenReplacedOrDeleted_ThenReferenced()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);
        await CreateEhrAsync(stores, Tenant1, SubjectA);
        EhrIds second = await CreateEhrAsync(stores, Tenant1, SubjectB);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(second.EhrId, Guid.NewGuid(), TestRm.At(1), templateId: Vitals));

        await AssertReferencedAsync(stores, Tenant1, original);
    }

    [Fact]
    public async Task GivenACommitThatFailedAPrecondition_WhenTheTemplateItNamedIsReplaced_ThenItIsNotReferenced()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Template(Vitals, "<original/>"));
        CommitResult failed = await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.CreateComposition(Guid.NewGuid(), Guid.NewGuid(), TestRm.At(1), templateId: Vitals), null, CancellationToken.None);
        failed.ShouldBeOfType<CommitResult.EhrNotFound>();
        TemplateRecord replacement = Template(Vitals, "<replacement/>");

        (await Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(replacement);
    }

    [Fact]
    public async Task GivenATemplateIdOnlyACompositionNames_WhenReplacedOrDeleted_ThenNotFoundIsAnsweredBeforeReferenced()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1), templateId: Vitals));

        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(Vitals, "<new/>"), CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [InlineData("vitals ")]
    [InlineData("Vitals")]
    [InlineData(" vitals")]
    public async Task GivenCompositionsNamingAnIdThatDiffersOrdinally_WhenTheTemplateIsReplacedAndDeleted_ThenItIsNotReferenced(string named)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await AddAsync(stores, Tenant1, Template(Vitals, "<original/>"));
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1), templateId: named));
        TemplateRecord replacement = Template(Vitals, "<replacement/>");

        (await Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(replacement));
    }

    [Theory]
    [InlineData("vitals ")]
    [InlineData("Vitals")]
    public async Task GivenATemplate_WhenAnIdThatDiffersOrdinallyIsReplacedOrDeleted_ThenNotFoundAndTheTemplateIsKept(string requested)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);

        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(requested, "<new/>"), CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());
        (await Lifecycle(stores).DeleteAsync(Tenant1, requested, CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());

        (await stores.Templates.ListAsync(Tenant1, CancellationToken.None)).ShouldBe([original]);
    }

    [Fact]
    public async Task GivenTheSameTemplateIdInTwoTenantsReferencedOnlyInTheSecond_WhenEachIsReplacedAndDeleted_ThenOnlyTheSecondIsRefused()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord first = Template(Vitals, "<first/>");
        TemplateRecord second = Template(Vitals, "<second/>");
        await AddAsync(stores, Tenant1, first);
        await AddAsync(stores, Tenant2, second);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant2);
        await CommitAsync(stores, Tenant2, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1), templateId: Vitals));
        TemplateRecord replacement = Template(Vitals, "<replacement/>");

        (await Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Replaced(first));
        (await stores.Templates.GetAsync(Tenant2, Vitals, CancellationToken.None)).ShouldBe(second);
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(replacement));
        (await stores.Templates.GetAsync(Tenant2, Vitals, CancellationToken.None)).ShouldBe(second);

        await AssertReferencedAsync(stores, Tenant2, second);
    }

    [Fact]
    public async Task GivenATemplateInTheSecondTenantOnly_WhenTheFirstTenantReplacesOrDeletesItsId_ThenNotFoundAndTheSecondTenantsIsKept()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord second = Template(Vitals, "<second/>");
        await AddAsync(stores, Tenant2, second);

        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(Vitals, "<new/>"), CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.NotFound());

        (await stores.Templates.GetAsync(Tenant2, Vitals, CancellationToken.None)).ShouldBe(second);
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheDefaultTenant_WhenReplacingOrDeleting_ThenItThrowsArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentException>(() => Lifecycle(stores).ReplaceAsync(default, Template(Vitals, "<x/>"), CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(() => Lifecycle(stores).DeleteAsync(default, Vitals, CancellationToken.None));
    }

    [Fact]
    public async Task GivenNullArguments_WhenReplacingOrDeleting_ThenItThrowsArgumentNullException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentNullException>(() => Lifecycle(stores).ReplaceAsync(Tenant1, null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => Lifecycle(stores).DeleteAsync(Tenant1, null!, CancellationToken.None));
    }

    [Fact]
    public async Task GivenAProtectedTemplate_WhenReplacedOrDeleted_ThenReferencedAndItIsKept()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);

        await ProtectAsync(stores, Tenant1, Owner, original);

        await AssertReferencedAsync(stores, Tenant1, original);
    }

    [Fact]
    public async Task GivenAProtectedTemplate_WhenReplacedByItsOwnText_ThenUnchangedIsAnsweredBeforeReferenced()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord original = Template(Vitals, "<original/>");
        await AddAsync(stores, Tenant1, original);
        await ProtectAsync(stores, Tenant1, Owner, original);

        (await Lifecycle(stores).ReplaceAsync(Tenant1, Template(Vitals, "<original/>", minutes: 5), CancellationToken.None))
            .ShouldBe(new TemplateChangeResult.Unchanged(original));
    }

    [Fact]
    public async Task GivenAProtectedSet_WhenProtectedAgainWithTheSameSet_ThenItSucceedsAndTheTemplatesStayProtected()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        TemplateRecord other = Template(Other, "<other/>");
        await AddAsync(stores, Tenant1, vitals);
        await AddAsync(stores, Tenant1, other);
        await ProtectAsync(stores, Tenant1, Owner, vitals, other);

        await ProtectAsync(stores, Tenant1, Owner, vitals, other);

        await AssertReferencedAsync(stores, Tenant1, vitals);
        await AssertReferencedAsync(stores, Tenant1, other);
    }

    [Fact]
    public async Task GivenAProtectedSet_WhenTheOwnerProtectsASmallerSet_ThenTheTemplatesItNoLongerNamesAreReleased()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        TemplateRecord other = Template(Other, "<other/>");
        await AddAsync(stores, Tenant1, vitals);
        await AddAsync(stores, Tenant1, other);
        await ProtectAsync(stores, Tenant1, Owner, vitals, other);

        await ProtectAsync(stores, Tenant1, Owner, vitals);

        await AssertReferencedAsync(stores, Tenant1, vitals);
        (await Lifecycle(stores).DeleteAsync(Tenant1, Other, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(other));
    }

    [Fact]
    public async Task GivenAProtectedSet_WhenTheOwnerProtectsAnEmptySet_ThenEveryTemplateIsReleased()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        await AddAsync(stores, Tenant1, vitals);
        await ProtectAsync(stores, Tenant1, Owner, vitals);

        await ProtectAsync(stores, Tenant1, Owner);

        TemplateRecord replacement = Template(Vitals, "<replacement/>", minutes: 5);
        (await Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Replaced(vitals));
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(replacement));
    }

    [Fact]
    public async Task GivenTwoOwnersProtectingOneTemplate_WhenOneReleases_ThenTheOtherKeepsItProtected()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        TemplateRecord other = Template(Other, "<other/>");
        await AddAsync(stores, Tenant1, vitals);
        await AddAsync(stores, Tenant1, other);
        await ProtectAsync(stores, Tenant1, Owner, vitals);
        await ProtectAsync(stores, Tenant1, SecondOwner, vitals, other);

        await ProtectAsync(stores, Tenant1, SecondOwner);

        await AssertReferencedAsync(stores, Tenant1, vitals);
        (await Lifecycle(stores).DeleteAsync(Tenant1, Other, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(other));
    }

    [Fact]
    public async Task GivenOwnersThatDifferOrdinally_WhenOneReleases_ThenTheOtherKeepsItsProtection()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        await AddAsync(stores, Tenant1, vitals);
        await ProtectAsync(stores, Tenant1, Owner, vitals);

        await ProtectAsync(stores, Tenant1, Owner.ToUpperInvariant());
        await ProtectAsync(stores, Tenant1, Owner + " ");

        await AssertReferencedAsync(stores, Tenant1, vitals);
    }

    [Fact]
    public async Task GivenASetWithAMissingTemplateAndAnotherRevision_WhenProtected_ThenBothAreReportedInOrdinalOrderAndNothingChanges()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        TemplateRecord other = Template(Other, "<other/>");
        TemplateRecord labs = Template("labs", "<labs/>");
        await AddAsync(stores, Tenant1, vitals);
        await AddAsync(stores, Tenant1, other);
        await AddAsync(stores, Tenant1, labs);
        await ProtectAsync(stores, Tenant1, Owner, vitals);

        // "labs" matches, "vitals" names another revision and "missing" is no template of the tenant: nothing is protected,
        // and the owner's previous set (vitals) stays.
        TemplateProtectionResult result = await Lifecycle(stores).ProtectAsync(
            Tenant1,
            Owner,
            new Dictionary<string, TemplateRevision>(StringComparer.Ordinal)
            {
                ["vitals"] = TemplateRevision.Of("<vitals version=\"0\"/>"),
                ["missing"] = TemplateRevision.Of("<missing/>"),
                ["labs"] = TemplateRevision.Of(labs.OptXml),
            },
            CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.MismatchedTemplateIds.ShouldBe(["missing", "vitals"]);
        await AssertReferencedAsync(stores, Tenant1, vitals);
        (await Lifecycle(stores).DeleteAsync(Tenant1, "labs", CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(labs));
        (await stores.Templates.GetAsync(Tenant1, "missing", CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [InlineData("vitals ")]
    [InlineData("Vitals")]
    public async Task GivenATemplate_WhenAnIdThatDiffersOrdinallyIsProtected_ThenItIsMismatchedAndTheTemplateStaysReplaceable(string named)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        await AddAsync(stores, Tenant1, vitals);

        TemplateProtectionResult result = await Lifecycle(stores).ProtectAsync(
            Tenant1, Owner, new Dictionary<string, TemplateRevision> { [named] = TemplateRevision.Of(vitals.OptXml) }, CancellationToken.None);

        result.MismatchedTemplateIds.ShouldBe([named]);
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(vitals));
    }

    [Fact]
    public async Task GivenTheSameTemplateIdInTwoTenantsProtectedOnlyInTheFirst_WhenEachIsReplaced_ThenOnlyTheFirstIsRefused()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord first = Template(Vitals, "<first/>");
        TemplateRecord second = Template(Vitals, "<second/>");
        await AddAsync(stores, Tenant1, first);
        await AddAsync(stores, Tenant2, second);
        await ProtectAsync(stores, Tenant1, Owner, first);

        TemplateRecord replacement = Template(Vitals, "<replacement/>", minutes: 5);
        (await Lifecycle(stores).ReplaceAsync(Tenant2, replacement, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Replaced(second));
        await AssertReferencedAsync(stores, Tenant1, first);

        // The second tenant's revision of the id is not the first's, so the first tenant's protection says nothing of it.
        (await Lifecycle(stores).ProtectAsync(Tenant2, Owner, Revisions(first), CancellationToken.None)).MismatchedTemplateIds.ShouldBe([Vitals]);
        (await Lifecycle(stores).DeleteAsync(Tenant2, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(replacement));
    }

    [Fact]
    public async Task GivenTheDefaultTenant_WhenProtecting_ThenItThrowsArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentException>(() => Lifecycle(stores).ProtectAsync(default, Owner, Revisions(), CancellationToken.None));
    }

    [Fact]
    public async Task GivenInvalidArguments_WhenProtecting_ThenItThrowsAndNothingIsProtected()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        await AddAsync(stores, Tenant1, vitals);
        ITemplateLifecycle lifecycle = Lifecycle(stores);

        await Should.ThrowAsync<ArgumentNullException>(() => lifecycle.ProtectAsync(Tenant1, null!, Revisions(vitals), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => lifecycle.ProtectAsync(Tenant1, Owner, null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => lifecycle.ProtectAsync(
            Tenant1, Owner, new Dictionary<string, TemplateRevision> { [Vitals] = null! }, CancellationToken.None));
        var empty = await Should.ThrowAsync<ArgumentException>(() => lifecycle.ProtectAsync(Tenant1, string.Empty, Revisions(vitals), CancellationToken.None));
        empty.ShouldNotBeOfType<ArgumentNullException>();

        (await lifecycle.DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(vitals));
    }

    [Fact]
    public async Task GivenAProtectionAndAReplacementOfItsTemplateStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheStateMatchesIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            string templateId = $"race-protect-replace-{iteration}";
            TemplateRecord original = Template(templateId, "<original/>");
            TemplateRecord replacement = Template(templateId, "<replacement/>", minutes: 1);
            await AddAsync(stores, Tenant1, original);

            (TemplateProtectionResult protection, TemplateChangeResult changed) = await RaceAsync(
                iteration,
                () => Lifecycle(stores).ProtectAsync(Tenant1, $"race-{iteration}", Revisions(original), CancellationToken.None),
                () => Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None));

            if (protection.IsSuccess)
            {
                changed.ShouldBe(new TemplateChangeResult.Referenced(), $"iteration {iteration}: the protection won, so the replacement must see it");
                await AssertReferencedAsync(stores, Tenant1, original);
            }
            else
            {
                protection.MismatchedTemplateIds.ShouldBe([templateId], $"iteration {iteration}");
                changed.ShouldBe(new TemplateChangeResult.Replaced(original), $"iteration {iteration}: the protection lost, so the replacement must have applied");
                (await Lifecycle(stores).DeleteAsync(Tenant1, templateId, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(replacement));
            }
        }
    }

    [Fact]
    public async Task GivenAProtectionAndADeletionOfItsTemplateStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheStateMatchesIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            string templateId = $"race-protect-delete-{iteration}";
            TemplateRecord original = Template(templateId, "<original/>");
            await AddAsync(stores, Tenant1, original);

            (TemplateProtectionResult protection, TemplateChangeResult changed) = await RaceAsync(
                iteration,
                () => Lifecycle(stores).ProtectAsync(Tenant1, $"race-{iteration}", Revisions(original), CancellationToken.None),
                () => Lifecycle(stores).DeleteAsync(Tenant1, templateId, CancellationToken.None));

            if (protection.IsSuccess)
            {
                changed.ShouldBe(new TemplateChangeResult.Referenced(), $"iteration {iteration}: the protection won, so the deletion must see it");
                await AssertReferencedAsync(stores, Tenant1, original);
            }
            else
            {
                protection.MismatchedTemplateIds.ShouldBe([templateId], $"iteration {iteration}");
                changed.ShouldBe(new TemplateChangeResult.Deleted(original), $"iteration {iteration}: the protection lost, so the deletion must have applied");
                (await stores.Templates.GetAsync(Tenant1, templateId, CancellationToken.None)).ShouldBeNull();
            }
        }
    }

    [Fact]
    public async Task GivenAnAbsentTemplate_WhenProvisioned_ThenItIsAddedStoredAsGivenAndProtectedAtOnce()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>", minutes: 3);

        TemplateProvisionResult result = await Lifecycle(stores).ProvisionAsync(Tenant1, Owner, [vitals], CancellationToken.None);

        result.Outcomes.ShouldBe([TemplateProvisionOutcome.Added]);
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(vitals);
        await AssertReferencedAsync(stores, Tenant1, vitals);
    }

    [Fact]
    public async Task GivenATemplateWithTheSameText_WhenProvisioned_ThenItIsExistingItsStoredRecordIsKeptAndItIsProtected()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord stored = Template(Vitals, "<vitals/>", minutes: 1);
        await AddAsync(stores, Tenant1, stored);

        // The same text with other metadata and timestamp: the revision alone decides, and the stored record is kept whole.
        TemplateProvisionResult result = await Lifecycle(stores).ProvisionAsync(
            Tenant1, Owner, [new TemplateRecord(Vitals, "<vitals/>", "Other concept", null, TestRm.At(7))], CancellationToken.None);

        result.Outcomes.ShouldBe([TemplateProvisionOutcome.Existing]);
        await AssertReferencedAsync(stores, Tenant1, stored);
    }

    [Theory]
    [InlineData("<vitals version=\"2\"/>")]
    [InlineData("<vitals/> ")]
    [InlineData("\uFEFF<vitals/>")]
    public async Task GivenATemplateWithOtherText_WhenProvisioned_ThenItDiffersAndIsNeitherChangedNorClaimed(string text)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord stored = Template(Vitals, "<vitals/>", minutes: 1);
        await AddAsync(stores, Tenant1, stored);

        TemplateProvisionResult result = await Lifecycle(stores).ProvisionAsync(Tenant1, Owner, [Template(Vitals, text, minutes: 5)], CancellationToken.None);

        result.Outcomes.ShouldBe([TemplateProvisionOutcome.Differs]);
        (await stores.Templates.GetAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(stored);
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(stored));
    }

    [Fact]
    public async Task GivenAMixedList_WhenProvisioned_ThenEachOutcomeIsAnsweredInOrderAndTheOthersApplyWhateverOneDiffers()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord same = Template(Other, "<other/>");
        TemplateRecord different = Template("labs", "<labs/>");
        await AddAsync(stores, Tenant1, same);
        await AddAsync(stores, Tenant1, different);
        TemplateRecord added = Template(Vitals, "<vitals/>", minutes: 2);

        TemplateProvisionResult result = await Lifecycle(stores).ProvisionAsync(
            Tenant1, Owner, [Template("labs", "<labs version=\"2\"/>"), added, same], CancellationToken.None);

        result.Outcomes.ShouldBe([TemplateProvisionOutcome.Differs, TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Existing]);
        await AssertReferencedAsync(stores, Tenant1, added);
        await AssertReferencedAsync(stores, Tenant1, same);
        (await Lifecycle(stores).DeleteAsync(Tenant1, "labs", CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(different));
    }

    [Fact]
    public async Task GivenAnOwnersProtectedSet_WhenTheOwnerProvisions_ThenTheSetGrowsAndAReleaseFreesEveryTemplate()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord other = Template(Other, "<other/>");
        await AddAsync(stores, Tenant1, other);
        await ProtectAsync(stores, Tenant1, Owner, other);
        TemplateRecord vitals = Template(Vitals, "<vitals/>");

        (await Lifecycle(stores).ProvisionAsync(Tenant1, Owner, [vitals], CancellationToken.None)).Outcomes.ShouldBe([TemplateProvisionOutcome.Added]);

        await AssertReferencedAsync(stores, Tenant1, other);
        await AssertReferencedAsync(stores, Tenant1, vitals);
        await ProtectAsync(stores, Tenant1, Owner);
        (await Lifecycle(stores).DeleteAsync(Tenant1, Other, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(other));
        (await Lifecycle(stores).DeleteAsync(Tenant1, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(vitals));
    }

    [Fact]
    public async Task GivenTwoOwners_WhenOneProvisionsATemplateTheOtherProtects_ThenReleasingEitherKeepsItProtected()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        await AddAsync(stores, Tenant1, vitals);
        await ProtectAsync(stores, Tenant1, Owner, vitals);

        (await Lifecycle(stores).ProvisionAsync(Tenant1, SecondOwner, [vitals], CancellationToken.None)).Outcomes.ShouldBe([TemplateProvisionOutcome.Existing]);
        await ProtectAsync(stores, Tenant1, SecondOwner);

        await AssertReferencedAsync(stores, Tenant1, vitals);
    }

    [Fact]
    public async Task GivenOneTemplateIdTwiceInTheList_WhenProvisioned_ThenItThrowsArgumentExceptionAndNothingIsStored()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord[] templates = [Template(Other, "<other/>"), Template(Vitals, "<vitals/>"), Template(Vitals, "<vitals version=\"2\"/>")];

        var thrown = await Should.ThrowAsync<ArgumentException>(() => Lifecycle(stores).ProvisionAsync(Tenant1, Owner, templates, CancellationToken.None));

        thrown.ShouldNotBeOfType<ArgumentNullException>();
        (await stores.Templates.ListAsync(Tenant1, CancellationToken.None)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("vitals ")]
    [InlineData("Vitals")]
    public async Task GivenIdsThatDifferOrdinally_WhenProvisionedTogether_ThenEachIsItsOwnTemplate(string other)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord vitals = Template(Vitals, "<vitals/>");
        TemplateRecord differing = Template(other, "<vitals version=\"2\"/>");

        (await Lifecycle(stores).ProvisionAsync(Tenant1, Owner, [vitals, differing], CancellationToken.None)).Outcomes
            .ShouldBe([TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Added]);

        await AssertReferencedAsync(stores, Tenant1, vitals);
        await AssertReferencedAsync(stores, Tenant1, differing);
    }

    [Fact]
    public async Task GivenTheSameTemplateIdInTwoTenants_WhenEachProvisions_ThenEachTenantDecidesAgainstItsOwnTemplate()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord second = Template(Vitals, "<second/>");
        await AddAsync(stores, Tenant2, second);
        TemplateRecord first = Template(Vitals, "<first/>");

        (await Lifecycle(stores).ProvisionAsync(Tenant1, Owner, [first], CancellationToken.None)).Outcomes.ShouldBe([TemplateProvisionOutcome.Added]);
        (await Lifecycle(stores).ProvisionAsync(Tenant2, Owner, [first], CancellationToken.None)).Outcomes.ShouldBe([TemplateProvisionOutcome.Differs]);

        await AssertReferencedAsync(stores, Tenant1, first);
        (await stores.Templates.GetAsync(Tenant2, Vitals, CancellationToken.None)).ShouldBe(second);
        (await Lifecycle(stores).DeleteAsync(Tenant2, Vitals, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(second));
    }

    [Fact]
    public async Task GivenInvalidArguments_WhenProvisioning_ThenItThrowsAndNothingIsStored()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        ITemplateLifecycle lifecycle = Lifecycle(stores);
        TemplateRecord vitals = Template(Vitals, "<vitals/>");

        await Should.ThrowAsync<ArgumentException>(() => lifecycle.ProvisionAsync(default, Owner, [vitals], CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => lifecycle.ProvisionAsync(Tenant1, null!, [vitals], CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => lifecycle.ProvisionAsync(Tenant1, Owner, null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => lifecycle.ProvisionAsync(Tenant1, Owner, [vitals, null!], CancellationToken.None));
        var empty = await Should.ThrowAsync<ArgumentException>(() => lifecycle.ProvisionAsync(Tenant1, string.Empty, [vitals], CancellationToken.None));
        empty.ShouldNotBeOfType<ArgumentNullException>();

        (await stores.Templates.ListAsync(Tenant1, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAProvisionAndAReplacementOfItsTemplateStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheStateMatchesIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            string templateId = $"race-provision-replace-{iteration}";
            TemplateRecord original = Template(templateId, "<original/>");
            TemplateRecord replacement = Template(templateId, "<replacement/>", minutes: 1);
            await AddAsync(stores, Tenant1, original);

            (TemplateProvisionResult provision, TemplateChangeResult changed) = await RaceAsync(
                iteration,
                () => Lifecycle(stores).ProvisionAsync(Tenant1, $"race-{iteration}", [original], CancellationToken.None),
                () => Lifecycle(stores).ReplaceAsync(Tenant1, replacement, CancellationToken.None));

            if (provision.Outcomes[0] == TemplateProvisionOutcome.Existing)
            {
                changed.ShouldBe(new TemplateChangeResult.Referenced(), $"iteration {iteration}: the provision won, so the replacement must see it");
                await AssertReferencedAsync(stores, Tenant1, original);
            }
            else
            {
                provision.Outcomes.ShouldBe([TemplateProvisionOutcome.Differs], $"iteration {iteration}");
                changed.ShouldBe(new TemplateChangeResult.Replaced(original), $"iteration {iteration}: the provision lost, so the replacement must have applied");
                (await Lifecycle(stores).DeleteAsync(Tenant1, templateId, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(replacement));
            }
        }
    }

    // One owner, two calls at once: a protection of one template and a provision of another. Either serial order leaves the
    // protected template protected and the provisioned one added; a store that rewrites the owner's set from a stale read
    // loses the protection.
    [Fact]
    public async Task GivenAProtectionAndAProvisionForOneOwnerStartedTogether_WhenBothComplete_ThenTheStateMatchesOneSerialOrder()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            string owner = $"race-owner-{iteration}";
            TemplateRecord protectedOne = Template($"race-protected-{iteration}", "<protected/>");
            TemplateRecord provisioned = Template($"race-provisioned-{iteration}", "<provisioned/>");
            await AddAsync(stores, Tenant1, protectedOne);

            (TemplateProtectionResult protection, TemplateProvisionResult provision) = await RaceAsync(
                iteration,
                () => Lifecycle(stores).ProtectAsync(Tenant1, owner, Revisions(protectedOne), CancellationToken.None),
                () => Lifecycle(stores).ProvisionAsync(Tenant1, owner, [provisioned], CancellationToken.None));

            protection.IsSuccess.ShouldBeTrue($"iteration {iteration}");
            provision.Outcomes.ShouldBe([TemplateProvisionOutcome.Added], $"iteration {iteration}");
            await AssertReferencedAsync(stores, Tenant1, protectedOne);

            // Protection first leaves both protected; the provision first is replaced by the protection, freeing it.
            TemplateChangeResult deleted = await Lifecycle(stores).DeleteAsync(Tenant1, provisioned.TemplateId, CancellationToken.None);
            if (deleted is TemplateChangeResult.Referenced)
            {
                (await stores.Templates.GetAsync(Tenant1, provisioned.TemplateId, CancellationToken.None)).ShouldBe(provisioned);
            }
            else
            {
                deleted.ShouldBe(new TemplateChangeResult.Deleted(provisioned), $"iteration {iteration}");
            }
        }
    }

    // One owner, two provisions of different templates at once: the set only grows, so in either order both are protected.
    [Fact]
    public async Task GivenTwoProvisionsForOneOwnerStartedTogether_WhenBothComplete_ThenBothTemplatesAreProtected()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            string owner = $"race-owner-{iteration}";
            TemplateRecord first = Template($"race-first-{iteration}", "<first/>");
            TemplateRecord second = Template($"race-second-{iteration}", "<second/>");

            (TemplateProvisionResult one, TemplateProvisionResult two) = await RaceAsync(
                iteration,
                () => Lifecycle(stores).ProvisionAsync(Tenant1, owner, [first], CancellationToken.None),
                () => Lifecycle(stores).ProvisionAsync(Tenant1, owner, [second], CancellationToken.None));

            one.Outcomes.ShouldBe([TemplateProvisionOutcome.Added], $"iteration {iteration}");
            two.Outcomes.ShouldBe([TemplateProvisionOutcome.Added], $"iteration {iteration}");
            await AssertReferencedAsync(stores, Tenant1, first);
            await AssertReferencedAsync(stores, Tenant1, second);
        }
    }

    private static ITemplateLifecycle Lifecycle(OpenEhrStoreSet stores) => stores.TemplateLifecycle.ShouldNotBeNull();

    // Two provisions at once proposing different texts for the same two absent ids, each for its own owner: one whole batch
    // wins. The winner is all Added and its owner protects both; the loser is all Differs and protects neither; both stored
    // rows are the winner's. A store that decides or applies the records of one call one at a time can split them.
    [Fact]
    public async Task GivenTwoProvisionsOfOtherTextsForTheSameIdsStartedTogether_WhenBothComplete_ThenOneWholeBatchWins()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            string first = $"race-batch-a-{iteration}";
            string second = $"race-batch-b-{iteration}";
            TemplateRecord[] left = [Template(first, "<left/>"), Template(second, "<left/>")];
            TemplateRecord[] right = [Template(first, "<right/>", minutes: 1), Template(second, "<right/>", minutes: 1)];
            string leftOwner = $"race-left-{iteration}";
            string rightOwner = $"race-right-{iteration}";

            (TemplateProvisionResult leftResult, TemplateProvisionResult rightResult) = await RaceAsync(
                iteration,
                () => Lifecycle(stores).ProvisionAsync(Tenant1, leftOwner, left, CancellationToken.None),
                () => Lifecycle(stores).ProvisionAsync(Tenant1, rightOwner, right, CancellationToken.None));

            TemplateProvisionOutcome[] added = [TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Added];
            TemplateProvisionOutcome[] differs = [TemplateProvisionOutcome.Differs, TemplateProvisionOutcome.Differs];
            bool leftWon = leftResult.Outcomes.SequenceEqual(added);
            (TemplateRecord[] winner, string winnerOwner, TemplateProvisionResult loserResult, string loserOwner) = leftWon
                ? (left, leftOwner, rightResult, rightOwner)
                : (right, rightOwner, leftResult, leftOwner);
            (leftWon ? leftResult : rightResult).Outcomes.ShouldBe(added, $"iteration {iteration}: the winner adds both");
            loserResult.Outcomes.ShouldBe(differs, $"iteration {iteration}: the loser adds neither");
            (await stores.Templates.GetAsync(Tenant1, first, CancellationToken.None)).ShouldBe(winner[0], $"iteration {iteration}");
            (await stores.Templates.GetAsync(Tenant1, second, CancellationToken.None)).ShouldBe(winner[1], $"iteration {iteration}");

            // The loser's owner protects nothing: once the winner's owner is released both rows can be deleted.
            await AssertReferencedAsync(stores, Tenant1, winner[0]);
            await AssertReferencedAsync(stores, Tenant1, winner[1]);
            await ProtectAsync(stores, Tenant1, winnerOwner);
            (await Lifecycle(stores).DeleteAsync(Tenant1, first, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(winner[0]), $"iteration {iteration}: {loserOwner}");
            (await Lifecycle(stores).DeleteAsync(Tenant1, second, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Deleted(winner[1]), $"iteration {iteration}: {loserOwner}");
        }
    }

    private static TemplateRecord Template(string templateId, string optXml, int minutes = 0) =>
        new(templateId, optXml, "Vitals", "openEHR-EHR-COMPOSITION.vitals.v1", TestRm.At(minutes));

    private static Dictionary<string, TemplateRevision> Revisions(params TemplateRecord[] templates) =>
        templates.ToDictionary(template => template.TemplateId, template => TemplateRevision.Of(template.OptXml), StringComparer.Ordinal);

    private static async Task ProtectAsync(OpenEhrStoreSet stores, TenantId tenantId, string owner, params TemplateRecord[] templates)
    {
        TemplateProtectionResult result = await Lifecycle(stores).ProtectAsync(tenantId, owner, Revisions(templates), CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
        result.MismatchedTemplateIds.ShouldBeEmpty();
    }

    // Starts two operations on two thread-pool threads released together by one barrier, one side spinning for an offset
    // that grows with the iteration, the side alternating, so the races sweep the start of each operation across the
    // other's (as TemplateRevisionPreconditionContractTests' races do).
    private static async Task<(TFirst First, TSecond Second)> RaceAsync<TFirst, TSecond>(
        int iteration, Func<Task<TFirst>> first, Func<Task<TSecond>> second)
    {
        int offset = (iteration / 2) * RaceOffsetStep;
        bool secondWaits = iteration % 2 == 0;
        using var barrier = new Barrier(participantCount: 2);
        Task<T> Gated<T>(Func<Task<T>> operation, int spins)
        {
            // Bounded, so a store that blocks one side forever fails the test instead of hanging it.
            barrier.SignalAndWait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the other side of the race never started");
            Thread.SpinWait(spins);
            return operation();
        }

        Task<TFirst> firstTask = Task.Run(() => Gated(first, secondWaits ? 0 : offset));
        Task<TSecond> secondTask = Task.Run(() => Gated(second, secondWaits ? offset : 0));
        await Task.WhenAll(firstTask, secondTask);
        return (await firstTask, await secondTask);
    }

    private static async Task AddAsync(OpenEhrStoreSet stores, TenantId tenantId, TemplateRecord template) =>
        (await stores.Templates.AddAsync(tenantId, template, CancellationToken.None)).ShouldBeTrue();

    private static async Task AssertReferencedAsync(OpenEhrStoreSet stores, TenantId tenantId, TemplateRecord stored)
    {
        (await Lifecycle(stores).ReplaceAsync(tenantId, Template(stored.TemplateId, "<replacement/>", minutes: 9), CancellationToken.None))
            .ShouldBe(new TemplateChangeResult.Referenced());
        (await Lifecycle(stores).DeleteAsync(tenantId, stored.TemplateId, CancellationToken.None)).ShouldBe(new TemplateChangeResult.Referenced());
        (await stores.Templates.GetAsync(tenantId, stored.TemplateId, CancellationToken.None)).ShouldBe(stored);
    }
}
