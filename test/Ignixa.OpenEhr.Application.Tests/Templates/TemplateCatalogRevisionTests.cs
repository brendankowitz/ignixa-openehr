// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>The catalog holds each template's parse with the revision of the stored text it parsed, and forgets on eviction.</summary>
public sealed class TemplateCatalogRevisionTests
{
    private const string TemplateId = "ignixa_revision.en.v1";

    private static readonly TenantId Tenant = new(1);
    private static readonly string Original = OptText.TestTemplate(TemplateId, string.Empty);
    private static readonly string Revised = Original + "\n<!-- revised -->";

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
    public async Task GivenAWarmedTemplate_WhenLookedUp_ThenTheWarmedRevisionIsReturnedWithoutReadingTheStore()
    {
        TemplateRevision warmedRevision = TemplateRevision.Of(Revised);
        _catalog.Warm(Tenant, CatalogTemplate.Parse(Revised), _catalog.BeginChange());

        (await _catalog.GetWithRevisionAsync(Tenant, TemplateId, CancellationToken.None)).ShouldNotBeNull().Revision.ShouldBe(warmedRevision);
        _counting.ReadsOf(TemplateId).ShouldBe(0);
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
}
