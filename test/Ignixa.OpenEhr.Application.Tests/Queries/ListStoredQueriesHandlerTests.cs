// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

public sealed class ListStoredQueriesHandlerTests
{
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly TenantId OtherTenant = ApplicationHarness.TenantB;
    private static readonly DateTimeOffset Saved = new(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);

    private readonly ScriptedStoredQueryStore _store = new();
    private readonly ListStoredQueriesHandler _handler;

    public ListStoredQueriesHandlerTests()
    {
        _handler = new ListStoredQueriesHandler(_store);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task GivenNoPattern_WhenListing_ThenEveryVersionOfEveryQueryIsListedByNameThenNumericVersion(string? pattern)
    {
        await SeedAsync();

        OpenEhrResult<IReadOnlyList<StoredQueryView>> result = await ListAsync(Tenant, pattern);

        result.Value.Select(Label).ShouldBe(
        [
            "org.example::compositions 1.0.0",
            "org.openehr::compositions 1.0.9",
            "org.openehr::compositions 1.0.10",
            "org.openehr::ehrs 2.0.0",
            "plain 1.0.0",
        ]);
    }

    [Fact]
    public async Task GivenAPlainPattern_WhenListing_ThenTheNamesStartingWithItAreListed()
    {
        await SeedAsync();

        (await ListAsync(Tenant, "org.openehr")).Value.Select(Label).ShouldBe(
        [
            "org.openehr::compositions 1.0.9",
            "org.openehr::compositions 1.0.10",
            "org.openehr::ehrs 2.0.0",
        ]);
        (await ListAsync(Tenant, "pla")).Value.Select(Label).ShouldBe(["plain 1.0.0"]);
        (await ListAsync(Tenant, "none")).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAQualifiedPattern_WhenListing_ThenAllVersionsOfThatQueryAreListed()
    {
        await SeedAsync();

        (await ListAsync(Tenant, "org.openehr::compositions")).Value.Select(Label).ShouldBe(
            ["org.openehr::compositions 1.0.9", "org.openehr::compositions 1.0.10"]);
        (await ListAsync(Tenant, "org.openehr::comp")).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenStoredQueries_WhenListing_ThenEachViewCarriesTheTypeSavedTimeAndText()
    {
        await SeedAsync();

        StoredQueryView view = (await ListAsync(Tenant, "plain")).Value.ShouldHaveSingleItem();

        view.ShouldBe(new StoredQueryView("plain", "AQL", "1.0.0", Saved, "SELECT 'plain' FROM EHR e"));
    }

    [Fact]
    public async Task GivenQueriesOfAnotherTenant_WhenListing_ThenNothingCrossesTenants()
    {
        await SeedAsync();

        (await ListAsync(OtherTenant, null)).Value.ShouldBeEmpty();
        (await ListAsync(OtherTenant, "org.openehr")).Value.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("a/b")]
    [InlineData("a*")]
    [InlineData("caf\u00E9")]
    [InlineData("zqmarker\n")]
    public async Task GivenAPatternWithOtherCharacters_WhenListing_ThenInvalidWithTheFixedSentenceAndTheStoreIsNotRead(string pattern)
    {
        OpenEhrResult<IReadOnlyList<StoredQueryView>> result = await ListAsync(Tenant, pattern);

        OpenEhrProblem.Invalid invalid = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        invalid.Errors.ShouldBe(["The query name pattern is not valid."]);
        _store.Lists.ShouldBe(0);
    }

    [Fact]
    public async Task GivenAPatternOfTheMaximumLength_WhenListing_ThenItIsAcceptedAndOneLongerIsNot()
    {
        (await ListAsync(Tenant, new string('a', 255))).IsSuccess.ShouldBeTrue();

        (await ListAsync(Tenant, new string('a', 256))).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        _store.Lists.ShouldBe(1);
    }

    [Theory]
    [InlineData("a:b")]
    [InlineData("::")]
    [InlineData("a::")]
    [InlineData("a-b_c.d")]
    public async Task GivenAPatternOfAllowedCharactersThatIsNotAName_WhenListing_ThenItIsAcceptedAndMatchesWhatItMatches(string pattern)
    {
        (await ListAsync(Tenant, pattern)).Value.ShouldBeEmpty();
        _store.Lists.ShouldBe(1);
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheStoredQueryPort_WhenListing_ThenNotSupportedBeforeAnythingIsValidatedOrRead()
    {
        var templates = new CountingTemplateStore(new InMemoryOpenEhrStore());

        OpenEhrResult<IReadOnlyList<StoredQueryView>> result = await new ListStoredQueriesHandler(templates)
            .HandleAsync(new ListStoredQueriesQuery(Tenant, "a b"), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage does not support stored queries."));
        templates.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullRequest_WhenListing_ThenItThrowsArgumentNullException()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(null!, CancellationToken.None));
    }

    private static string Label(StoredQueryView view) => $"{view.Name} {view.Version}";

    private Task<OpenEhrResult<IReadOnlyList<StoredQueryView>>> ListAsync(TenantId tenant, string? pattern) =>
        _handler.HandleAsync(new ListStoredQueriesQuery(tenant, pattern), CancellationToken.None);

    private async Task SeedAsync()
    {
        foreach ((string name, string version) in (IEnumerable<(string, string)>)
            [
                ("plain", "1.0.0"),
                ("org.openehr::ehrs", "2.0.0"),
                ("org.openehr::compositions", "1.0.10"),
                ("org.openehr::compositions", "1.0.9"),
                ("org.example::compositions", "1.0.0"),
            ])
        {
            (await _store.AddAsync(
                Tenant,
                new StoredQueryRecord(QualifiedQueryName.Parse(name), QueryVersion.Parse(version), "AQL", $"SELECT '{name}' FROM EHR e", Saved),
                CancellationToken.None)).ShouldBeTrue();
        }
    }
}
