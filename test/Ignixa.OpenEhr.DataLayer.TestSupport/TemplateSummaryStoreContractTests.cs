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
/// Contract of the optional <see cref="ITemplateSummaryStore"/> port, which a store implements alongside
/// <see cref="ITemplateStore"/>. A DataLayer subscribes (subclasses this suite) once its store implements the port, and
/// every test then fails if it does not. A DataLayer whose store lacks the port does not subclass it, so it runs none of
/// these tests rather than passing them vacuously: this repository uses xUnit 2, which has no runtime skip
/// (<c>Assert.Skip</c> is xUnit 3), and an early return would be reported as a pass. The SQL Server store subscribes when
/// it implements the port (F59).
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

        IReadOnlyList<TemplateSummary> summaries = await SummariesOf(stores).ListSummariesAsync(Tenant1, CancellationToken.None);

        // Ordinal (UTF-16 code unit) order: "B" < "vitals" < "vitals " < "été" (U+00E9) < the surrogate pair (U+D83D ...).
        summaries.ShouldBe(
        [
            new TemplateSummary("B", "Upper", "openEHR-EHR-COMPOSITION.upper.v1", TestRm.At(1)),
            new TemplateSummary("vitals", "Vitals", "openEHR-EHR-COMPOSITION.vitals.v1", TestRm.At(3)),
            new TemplateSummary("vitals ", null, null, TestRm.At(4)),
            new TemplateSummary("\u00E9t\u00E9", null, "openEHR-EHR-COMPOSITION.summer.v1", TestRm.At(2)),
            new TemplateSummary("\U0001F600 vitals", "Smile", null, TestRm.At(5)),
        ]);
        IReadOnlyList<TemplateRecord> records = await stores.Templates.ListAsync(Tenant1, CancellationToken.None);
        summaries.ShouldBe([.. records.Select(TemplateSummary.From)]);
    }

    [Fact]
    public async Task GivenTemplatesWithTheSameIdInTwoTenants_WhenSummariesAreListed_ThenEachTenantSeesOnlyItsOwn()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        ITemplateSummaryStore summaries = SummariesOf(stores);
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

        await Should.ThrowAsync<ArgumentException>(() => SummariesOf(stores).ListSummariesAsync(none, CancellationToken.None));
    }

    private static ITemplateSummaryStore SummariesOf(OpenEhrStoreSet stores) =>
        stores.TemplateSummaries.ShouldNotBeNull("A DataLayer that runs this suite must implement ITemplateSummaryStore on its template store.");
}
