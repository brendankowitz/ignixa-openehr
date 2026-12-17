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
/// (in any EHR, at any point of its history) names it, and a replacement by the stored text itself writes nothing
/// (<see cref="TemplateChangeResult.Unchanged"/>, referenced or not). A DataLayer subscribes (subclasses this suite) once its store
/// implements the port, and every test then fails if it does not. A DataLayer whose store lacks the port does not subclass
/// it, so it runs none of these tests rather than passing them vacuously (xUnit 2 has no runtime skip); the application
/// then refuses to replace or delete templates.
/// </summary>
public abstract class TemplateLifecycleContractTests : OpenEhrStoreContractTestBase
{
    private const string Vitals = "vitals";
    private const string Other = "other";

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

    private static ITemplateLifecycle Lifecycle(OpenEhrStoreSet stores) => stores.TemplateLifecycle.ShouldNotBeNull();

    private static TemplateRecord Template(string templateId, string optXml, int minutes = 0) =>
        new(templateId, optXml, "Vitals", "openEHR-EHR-COMPOSITION.vitals.v1", TestRm.At(minutes));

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
