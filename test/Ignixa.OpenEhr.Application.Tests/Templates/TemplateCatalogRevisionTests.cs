// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The catalog holds each template's parse with the revision of the stored text it parsed, forgets on eviction, and keeps
/// no entry older than a later change: a load that read the store before an eviction, or a change's publication begun
/// before one, never repopulates the key.
/// </summary>
public sealed class TemplateCatalogRevisionTests
{
    private const string TemplateId = "ignixa_revision.en.v1";

    private static readonly TenantId Tenant = new(1);
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string Revised = OptText.ReplaceFirst(Original, "<concept>Ignixa test composition</concept>", "<concept>Revised</concept>");
    private static readonly string Newest = OptText.ReplaceFirst(Original, "<concept>Ignixa test composition</concept>", "<concept>Newest</concept>");

    private readonly InMemoryOpenEhrStore _store = new();
    private readonly CountingTemplateStore _counting;
    private readonly TemplateCatalog _catalog;

    public TemplateCatalogRevisionTests()
    {
        _counting = new CountingTemplateStore(_store);
        _catalog = new TemplateCatalog(_counting, new OpenEhrApplicationOptions());
    }

    [Fact]
    public async Task GivenAStoredTemplate_WhenLoaded_ThenItsRevisionIsThatOfTheStoredText()
    {
        await AddAsync(Original);

        CatalogTemplate loaded = (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();

        loaded.Revision.ShouldBe(TemplateRevision.Of(Original));
        loaded.Template.TemplateId.ShouldBe(TemplateId);
    }

    [Fact]
    public async Task GivenAPublishedTemplate_WhenLookedUp_ThenItsParseAndRevisionComeFromTheOneTextWithoutReadingTheStore()
    {
        _catalog.Warm(Tenant, CatalogTemplate.Parse(Revised), _catalog.BeginChange());

        CatalogTemplate held = (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();

        held.Template.Concept.ShouldBe("Revised");
        held.Revision.ShouldBe(TemplateRevision.Of(Revised));
        _counting.ReadsOf(TemplateId).ShouldBe(0);
    }

    [Fact]
    public async Task GivenALoadThatReadTheStoreBeforeAReplacement_WhenItIsReleasedAfterTheEviction_ThenItDoesNotRepopulateTheCatalog()
    {
        await AddAsync(Original);
        var holding = new ReadThenHoldTemplateStore(_store);
        var catalog = new TemplateCatalog(holding, new OpenEhrApplicationOptions());
        Task<CatalogTemplate?> stale = catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None);
        await holding.Read;
        (await _store.ReplaceAsync(Tenant, Record(Revised), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        catalog.Evict(Tenant, TemplateId);

        holding.Release();

        // Its own waiters get what it read, but the key is not held: the next lookup reads the store again.
        (await stale).ShouldNotBeNull().Revision.ShouldBe(TemplateRevision.Of(Original));
        CatalogTemplate fresh = (await catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();
        fresh.Revision.ShouldBe(TemplateRevision.Of(Revised));
        fresh.Template.Concept.ShouldBe("Revised");
        holding.Reads.ShouldBe(2);
    }

    [Fact]
    public async Task GivenALoadThatReadTheStoreBeforeAReplacement_WhenItIsReleasedAfterThePublication_ThenThePublishedTemplateIsKept()
    {
        await AddAsync(Original);
        var holding = new ReadThenHoldTemplateStore(_store);
        var catalog = new TemplateCatalog(holding, new OpenEhrApplicationOptions());
        Task<CatalogTemplate?> stale = catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None);
        await holding.Read;
        TemplateCatalogChange change = catalog.BeginChange();
        (await _store.ReplaceAsync(Tenant, Record(Revised), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        catalog.Warm(Tenant, CatalogTemplate.Parse(Revised), change);

        holding.Release();

        (await stale).ShouldNotBeNull().Revision.ShouldBe(TemplateRevision.Of(Original));
        (await catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull().Revision.ShouldBe(TemplateRevision.Of(Revised));
        holding.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAChangeWhosePublicationIsDelayedPastANewerReplacement_WhenItPublishes_ThenTheCatalogAnswersTheNewerText()
    {
        await AddAsync(Original);
        TemplateCatalogChange older = _catalog.BeginChange();
        (await _store.ReplaceAsync(Tenant, Record(Revised), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        TemplateCatalogChange newer = _catalog.BeginChange();
        (await _store.ReplaceAsync(Tenant, Record(Newest), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        _catalog.Warm(Tenant, CatalogTemplate.Parse(Newest), newer);

        _catalog.Warm(Tenant, CatalogTemplate.Parse(Revised), older);

        CatalogTemplate held = (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();
        held.Revision.ShouldBe(TemplateRevision.Of(Newest));
        held.Template.Concept.ShouldBe("Newest");
    }

    [Fact]
    public async Task GivenAChangeWhosePublicationIsDelayedPastADeletion_WhenItPublishes_ThenTheCatalogFindsNone()
    {
        await AddAsync(Original);
        TemplateCatalogChange older = _catalog.BeginChange();
        (await _store.ReplaceAsync(Tenant, Record(Revised), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        (await _store.DeleteAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();
        _catalog.Evict(Tenant, TemplateId);

        _catalog.Warm(Tenant, CatalogTemplate.Parse(Revised), older);

        (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPublicationOfAnOlderChangeThatRanFirst_WhenTheNewerChangePublishes_ThenTheCatalogAnswersTheNewerText()
    {
        await AddAsync(Original);
        TemplateCatalogChange older = _catalog.BeginChange();
        (await _store.ReplaceAsync(Tenant, Record(Revised), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        TemplateCatalogChange newer = _catalog.BeginChange();
        (await _store.ReplaceAsync(Tenant, Record(Newest), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        _catalog.Warm(Tenant, CatalogTemplate.Parse(Revised), older);

        _catalog.Warm(Tenant, CatalogTemplate.Parse(Newest), newer);

        (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull().Revision.ShouldBe(TemplateRevision.Of(Newest));
    }

    [Fact]
    public async Task GivenAHeldTemplateReplacedInTheStore_WhenEvictedAndLookedUpAgain_ThenTheStoreIsReadAndTheNewRevisionReturned()
    {
        await AddAsync(Original);
        (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();
        (await _store.ReplaceAsync(Tenant, Record(Revised), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();

        // Until it is evicted the catalog answers what it holds.
        (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None))!.Revision.ShouldBe(TemplateRevision.Of(Original));
        _catalog.Evict(Tenant, TemplateId);

        (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None))!.Revision.ShouldBe(TemplateRevision.Of(Revised));
        _counting.ReadsOf(TemplateId).ShouldBe(2);
    }

    [Fact]
    public async Task GivenAHeldTemplateDeletedFromTheStore_WhenEvicted_ThenTheNextLookupFindsNone()
    {
        await AddAsync(Original);
        (await _catalog.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();
        (await _store.DeleteAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();

        _catalog.Evict(Tenant, TemplateId);

        (await _catalog.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenATemplateHeldInTwoTenants_WhenOneTenantsEntryIsEvicted_ThenTheOtherIsStillAnsweredWithoutAStoreRead()
    {
        var other = new TenantId(2);
        await AddAsync(Original);
        (await _store.AddAsync(other, Record(Original), CancellationToken.None)).ShouldBeTrue();
        (await _catalog.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull();
        (await _catalog.GetAsync(other, TemplateId, CancellationToken.None)).ShouldNotBeNull();

        _catalog.Evict(Tenant, TemplateId);
        (await _catalog.GetAsync(other, TemplateId, CancellationToken.None)).ShouldNotBeNull();

        _counting.ReadsIn(other).ShouldBe(1);
    }

    [Fact]
    public async Task GivenAKeyTheCatalogDoesNotHold_WhenEvicted_ThenNothingHappens()
    {
        _catalog.Evict(Tenant, TemplateId);

        (await _catalog.GetAsync(Tenant, TemplateId, CancellationToken.None)).ShouldBeNull();
    }

    private static TemplateRecord Record(string optXml) =>
        new(TemplateId, optXml, "Test", OpenEhrTestRm.CompositionArchetypeId, new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));

    private async Task AddAsync(string optXml) => (await _store.AddAsync(Tenant, Record(optXml), CancellationToken.None)).ShouldBeTrue();

    /// <summary>
    /// Delegates to the in-memory store; its first read reads the store at once, signals <see cref="Read"/>, and returns
    /// what it read only after <see cref="Release"/>: a load whose read ran before a change but completes after it.
    /// </summary>
    private sealed class ReadThenHoldTemplateStore(InMemoryOpenEhrStore inner) : ITemplateStore
    {
        private readonly TaskCompletionSource _read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public Task Read => _read.Task;

        public int Reads => Volatile.Read(ref _reads);

        public void Release() => _released.SetResult();

        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            inner.AddAsync(tenantId, templateRecord, cancellationToken);

        public async Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
        {
            TemplateRecord? record = await inner.GetAsync(tenantId, templateId, cancellationToken);
            if (Interlocked.Increment(ref _reads) == 1)
            {
                _read.SetResult();
                await _released.Task;
            }

            return record;
        }

        public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListSummariesAsync(tenantId, cancellationToken);
    }
}
