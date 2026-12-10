// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// How <see cref="ListTemplatesHandler"/> reads the store: the metadata-only <see cref="ITemplateSummaryStore"/> listing
/// when the template store implements it, else the full records, projected the same way.
/// </summary>
public sealed class ListTemplatesHandlerTests
{
    private static readonly TenantId Tenant = new(3);
    private static readonly DateTimeOffset Created = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task GivenStoreWithTheSummaryPort_WhenListing_ThenTheViewsComeFromItsSummariesAndNoRecordIsListed()
    {
        var store = new SummaryListingTemplateStore(
        [
            new TemplateSummary("B", "Upper", "openEHR-EHR-COMPOSITION.upper.v1", Created),
            new TemplateSummary("vitals ", null, null, Created.AddMinutes(1)),
        ]);
        using var cancellation = new CancellationTokenSource();

        OpenEhrResult<IReadOnlyList<TemplateView>> result =
            await new ListTemplatesHandler(store).HandleAsync(new ListTemplatesQuery(Tenant), cancellation.Token);

        result.Value.ShouldBe(
        [
            new TemplateView("B", "Upper", "openEHR-EHR-COMPOSITION.upper.v1", Created),
            new TemplateView("vitals ", null, null, Created.AddMinutes(1)),
        ]);
        store.SummaryListings.ShouldBe([(Tenant, cancellation.Token)]);
        store.RecordListings.ShouldBe(0);
    }

    [Fact]
    public async Task GivenStoreWithoutTheSummaryPort_WhenListing_ThenItsRecordsAreListedAndProjectedInTheirOrder()
    {
        var inner = new InMemoryOpenEhrStore();
        await inner.AddAsync(Tenant, new TemplateRecord("vitals", "<plain/>", null, "openEHR-EHR-COMPOSITION.vitals.v1", Created), CancellationToken.None);
        await inner.AddAsync(Tenant, new TemplateRecord("B", "<upper/>", "Upper", null, Created.AddMinutes(1)), CancellationToken.None);
        var store = new CountingTemplateStore(inner);
        store.ShouldNotBeAssignableTo<ITemplateSummaryStore>();

        OpenEhrResult<IReadOnlyList<TemplateView>> result =
            await new ListTemplatesHandler(store).HandleAsync(new ListTemplatesQuery(Tenant), CancellationToken.None);

        result.Value.ShouldBe(
        [
            new TemplateView("B", "Upper", null, Created.AddMinutes(1)),
            new TemplateView("vitals", null, "openEHR-EHR-COMPOSITION.vitals.v1", Created),
        ]);
    }
}
