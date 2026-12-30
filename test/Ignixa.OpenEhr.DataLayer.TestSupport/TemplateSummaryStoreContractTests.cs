// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of <see cref="ITemplateSummaryStore"/>, the listing every <see cref="ITemplateStore"/> has. Every DataLayer
/// subclasses this suite beside <see cref="TemplateStoreContractTests"/>.
/// </summary>
public abstract class TemplateSummaryStoreContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenTemplates_WhenSummariesAreListed_ThenTheyAreTheListedRecordsWithoutTheirOptXmlInOrdinalOrder()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TemplateRecord[] templates =
        [
            new("vitals ", "<trailing/>", null, null, TestRm.At(4)),
            new("\U0001F600 vitals", "<surrogate/>", "Smile", null, TestRm.At(5)),
            new("vitals", "<plain/>", "Vitals", "openEHR-EHR-COMPOSITION.vitals.v1", TestRm.At(3)),
            new("\u00E9t\u00E9", "<summer/>", null, "openEHR-EHR-COMPOSITION.summer.v1", TestRm.At(2)),
            new("B", "<upper/>", "Upper", "openEHR-EHR-COMPOSITION.upper.v1", TestRm.At(1)),
        ];
        foreach (TemplateRecord template in templates)
        {
            (await stores.Templates.AddAsync(Tenant1, template, CancellationToken.None)).ShouldBeTrue();
        }

        IReadOnlyList<TemplateSummary> summaries = await stores.Templates.ListSummariesAsync(Tenant1, CancellationToken.None);

        // Ordinal (UTF-16 code unit) order: "B" < "vitals" < "vitals " < "été" (U+00E9) < the surrogate pair (U+D83D ...).
        summaries.ShouldBe(
        [
            new TemplateSummary("B", "Upper", "openEHR-EHR-COMPOSITION.upper.v1", TestRm.At(1)),
            new TemplateSummary("vitals", "Vitals", "openEHR-EHR-COMPOSITION.vitals.v1", TestRm.At(3)),
            new TemplateSummary("vitals ", null, null, TestRm.At(4)),
            new TemplateSummary("\u00E9t\u00E9", null, "openEHR-EHR-COMPOSITION.summer.v1", TestRm.At(2)),
            new TemplateSummary("\U0001F600 vitals", "Smile", null, TestRm.At(5)),
        ]);
        IReadOnlyList<TemplateRecord> records = await stores.Templates.ListRecordsAsync(Tenant1, CancellationToken.None);
        summaries.ShouldBe([.. records.Select(TemplateSummary.From)]);
    }

    [Fact]
    public async Task GivenTemplatesWithTheSameIdInTwoTenants_WhenSummariesAreListed_ThenEachTenantSeesOnlyItsOwn()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        ITemplateSummaryStore summaries = stores.Templates;
        await stores.Templates.AddAsync(Tenant1, new TemplateRecord("vitals", "<one/>", "One", null, TestRm.At(1)), CancellationToken.None);

        (await summaries.ListSummariesAsync(Tenant2, CancellationToken.None)).ShouldBeEmpty();

        await stores.Templates.AddAsync(Tenant2, new TemplateRecord("vitals", "<two/>", "Two", null, TestRm.At(2)), CancellationToken.None);
        (await summaries.ListSummariesAsync(Tenant1, CancellationToken.None))
            .ShouldBe([new TemplateSummary("vitals", "One", null, TestRm.At(1))]);
        (await summaries.ListSummariesAsync(Tenant2, CancellationToken.None))
            .ShouldBe([new TemplateSummary("vitals", "Two", null, TestRm.At(2))]);
    }

    [Fact]
    public async Task GivenDefaultTenantId_WhenSummariesAreListed_ThenItThrowsArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TenantId none = default;

        await Should.ThrowAsync<ArgumentException>(() => stores.Templates.ListSummariesAsync(none, CancellationToken.None));
    }
}
