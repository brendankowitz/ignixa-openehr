// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The listing's ITS-REST filters (<c>template_id</c> and <c>concept</c> patterns with <c>*</c> wildcards, whole value,
/// ordinal) and paging (<c>offset</c>, <c>fetch</c>, applied after filtering, in ordinal template id order).
/// </summary>
public sealed class ListTemplatesFilterTests
{
    private const string NegativePaging = "offset and fetch must not be negative.";

    private static readonly TenantId Tenant = new(3);
    private static readonly DateTimeOffset Created = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);

    private static readonly TemplateSummary[] Templates =
    [
        Summary("Vitals", "Vital signs"),
        Summary("blood_pressure.v1", "Blood pressure"),
        Summary("blood_pressure.v2", "Blood Pressure"),
        Summary("body_weight.v1", null),
        Summary("vitals", "vitals"),
        Summary("vitals ", "Vitals*"),
    ];

    [Theory]
    [InlineData("blood_pressure.v1", new[] { "blood_pressure.v1" })]
    [InlineData("blood_*", new[] { "blood_pressure.v1", "blood_pressure.v2" })]
    [InlineData("*.v1", new[] { "blood_pressure.v1", "body_weight.v1" })]
    [InlineData("b*_*.v*", new[] { "blood_pressure.v1", "blood_pressure.v2", "body_weight.v1" })]
    [InlineData("*", new[] { "Vitals", "blood_pressure.v1", "blood_pressure.v2", "body_weight.v1", "vitals", "vitals " })]
    [InlineData("vitals", new[] { "vitals" })]
    [InlineData("vitals*", new[] { "vitals", "vitals " })]
    [InlineData("*itals", new[] { "Vitals", "vitals" })]
    [InlineData("blood", new string[0])]
    [InlineData("pressure", new string[0])]
    [InlineData("**pressure**", new[] { "blood_pressure.v1", "blood_pressure.v2" })]
    public async Task GivenATemplateIdPattern_WhenListing_ThenOnlyIdsItMatchesWhollyAndOrdinallyAreListed(string pattern, string[] expected)
    {
        IReadOnlyList<TemplateView> listed = (await ListAsync(new ListTemplatesQuery(Tenant) { TemplateIdPattern = pattern })).Value;

        listed.Select(view => view.TemplateId).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Blood pressure", new[] { "blood_pressure.v1" })]
    [InlineData("Blood*", new[] { "blood_pressure.v1", "blood_pressure.v2" })]
    [InlineData("*", new[] { "Vitals", "blood_pressure.v1", "blood_pressure.v2", "vitals", "vitals " })]
    [InlineData("vital*", new[] { "vitals" })]
    [InlineData("Vitals*", new[] { "vitals " })]
    public async Task GivenAConceptPattern_WhenListing_ThenTemplatesWithoutAConceptNeverMatch(string pattern, string[] expected)
    {
        IReadOnlyList<TemplateView> listed = (await ListAsync(new ListTemplatesQuery(Tenant) { ConceptPattern = pattern })).Value;

        listed.Select(view => view.TemplateId).ShouldBe(expected);
    }

    [Fact]
    public async Task GivenBothPatterns_WhenListing_ThenATemplateMustMatchBoth()
    {
        IReadOnlyList<TemplateView> listed = (await ListAsync(
            new ListTemplatesQuery(Tenant) { TemplateIdPattern = "*v*", ConceptPattern = "*essure" })).Value;

        listed.Select(view => view.TemplateId).ShouldBe(["blood_pressure.v1", "blood_pressure.v2"]);
    }

    [Fact]
    public async Task GivenNoPatterns_WhenListing_ThenEveryTemplateIsListedWithItsMetadata()
    {
        IReadOnlyList<TemplateView> listed = (await ListAsync(
            new ListTemplatesQuery(Tenant) { TemplateIdPattern = null, ConceptPattern = null })).Value;

        listed.ShouldBe(Templates.Select(t => new TemplateView(t.TemplateId, t.Concept, t.ArchetypeId, t.CreatedTimestamp)));
    }

    [Fact]
    public async Task GivenAnEmptyTemplateIdPattern_WhenListing_ThenNothingIsListedAsNoTemplateIdIsEmpty()
    {
        IReadOnlyList<TemplateView> listed = (await ListAsync(new ListTemplatesQuery(Tenant) { TemplateIdPattern = string.Empty })).Value;

        listed.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEmptyConceptPattern_WhenListing_ThenOnlyATemplateWithAnEmptyConceptIsListed()
    {
        TemplateSummary[] templates = [Summary("empty", string.Empty), Summary("missing", null), Summary("named", "Named")];

        OpenEhrResult<IReadOnlyList<TemplateView>> result = await new ListTemplatesHandler(new SummaryListingTemplateStore(templates))
            .HandleAsync(new ListTemplatesQuery(Tenant) { ConceptPattern = string.Empty }, CancellationToken.None);

        result.Value.Select(view => view.TemplateId).ShouldBe(["empty"]);
    }

    [Theory]
    [InlineData(0, null, new[] { "Vitals", "blood_pressure.v1", "blood_pressure.v2", "body_weight.v1", "vitals", "vitals " })]
    [InlineData(2, null, new[] { "blood_pressure.v2", "body_weight.v1", "vitals", "vitals " })]
    [InlineData(1, 2, new[] { "blood_pressure.v1", "blood_pressure.v2" })]
    [InlineData(0, 0, new string[0])]
    [InlineData(6, null, new string[0])]
    [InlineData(int.MaxValue, int.MaxValue, new string[0])]
    [InlineData(5, 10, new[] { "vitals " })]
    public async Task GivenOffsetAndFetch_WhenListing_ThenThePageIsTakenInTemplateIdOrder(int offset, int? fetch, string[] expected)
    {
        IReadOnlyList<TemplateView> listed = (await ListAsync(new ListTemplatesQuery(Tenant) { Offset = offset, Fetch = fetch })).Value;

        listed.Select(view => view.TemplateId).ShouldBe(expected);
    }

    [Fact]
    public async Task GivenAPatternAndPaging_WhenListing_ThenThePageIsTakenAfterFiltering()
    {
        IReadOnlyList<TemplateView> listed = (await ListAsync(
            new ListTemplatesQuery(Tenant) { TemplateIdPattern = "*.v*", Offset = 1, Fetch = 1 })).Value;

        listed.Select(view => view.TemplateId).ShouldBe(["blood_pressure.v2"]);
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, -1)]
    [InlineData(int.MinValue, int.MinValue)]
    public async Task GivenANegativeOffsetOrFetch_WhenListing_ThenInvalidAndTheStoreIsNotRead(int offset, int? fetch)
    {
        var store = new SummaryListingTemplateStore(Templates);

        OpenEhrResult<IReadOnlyList<TemplateView>> result = await new ListTemplatesHandler(store).HandleAsync(
            new ListTemplatesQuery(Tenant) { Offset = offset, Fetch = fetch }, CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NegativePaging]);
        store.SummaryListings.ShouldBeEmpty();
    }

    [Fact]
    public void GivenANewQuery_WhenReadingItsFiltersAndPaging_ThenThereAreNone()
    {
        var query = new ListTemplatesQuery(Tenant);

        query.TemplateIdPattern.ShouldBeNull();
        query.ConceptPattern.ShouldBeNull();
        query.Offset.ShouldBe(0);
        query.Fetch.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTemplatesInTwoTenants_WhenOneTenantListsWithAPatternAndPaging_ThenOnlyItsOwnTemplatesAreSelectedAndPaged()
    {
        var store = new DataLayer.InMemory.InMemoryOpenEhrStore();
        var other = new TenantId(4);
        foreach ((TenantId tenant, string templateId) in (ValueTuple<TenantId, string>[])[(Tenant, "a.v1"), (other, "a.v2"), (Tenant, "a.v3"), (other, "a.v0")])
        {
            (await store.AddAsync(tenant, new TemplateRecord(templateId, "<t/>", "A", null, Created), CancellationToken.None)).ShouldBeTrue();
        }

        OpenEhrResult<IReadOnlyList<TemplateView>> result = await new ListTemplatesHandler(store).HandleAsync(
            new ListTemplatesQuery(Tenant) { TemplateIdPattern = "a.*", Offset = 1, Fetch = 5 }, CancellationToken.None);

        result.Value.Select(view => view.TemplateId).ShouldBe(["a.v3"]);
    }

    private static TemplateSummary Summary(string templateId, string? concept) =>
        new(templateId, concept, "openEHR-EHR-COMPOSITION." + templateId.Trim() + ".v1", Created);

    private static Task<OpenEhrResult<IReadOnlyList<TemplateView>>> ListAsync(ListTemplatesQuery query) =>
        new ListTemplatesHandler(new SummaryListingTemplateStore(Templates)).HandleAsync(query, CancellationToken.None);
}
