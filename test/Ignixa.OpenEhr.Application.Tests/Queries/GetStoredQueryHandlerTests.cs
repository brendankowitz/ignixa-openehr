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

public sealed class GetStoredQueryHandlerTests
{
    private const string Marker = "zqmarker";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly TenantId OtherTenant = ApplicationHarness.TenantB;
    private static readonly DateTimeOffset Saved = new(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);

    private readonly ScriptedStoredQueryStore _store = new();
    private readonly GetStoredQueryHandler _handler;

    public GetStoredQueryHandlerTests()
    {
        _handler = new GetStoredQueryHandler(_store);
    }

    [Theory]
    [InlineData("1.0.9", "1.0.9")]
    [InlineData("1.0.10", "1.0.10")]
    [InlineData(null, "10.0.0")]
    [InlineData("", "10.0.0")]
    [InlineData("1", "1.10.0")]
    [InlineData("1.0", "1.0.10")]
    [InlineData("2", "2.0.0")]
    [InlineData("10", "10.0.0")]
    public async Task GivenSeveralVersions_WhenGetting_ThenTheExactOrLatestMatchingVersionIsReturned(string? version, string expected)
    {
        foreach (string stored in (string[])["1.0.0", "1.0.9", "1.0.10", "1.10.0", "2.0.0", "10.0.0"])
        {
            await AddAsync(Tenant, "org.openehr::compositions", stored);
        }

        OpenEhrResult<StoredQueryView> result = await GetAsync(Tenant, "org.openehr::compositions", version);

        result.Value.ShouldBe(new StoredQueryView("org.openehr::compositions", "AQL", expected, Saved, QueryFor(expected)));
    }

    [Theory]
    [InlineData("unknown", "1.0.0")]
    [InlineData("q", "1.0.1")]
    [InlineData("q", "1.1")]
    [InlineData("q", "2")]
    [InlineData("Q", null)]
    [InlineData("ns::q", null)]
    public async Task GivenNoMatch_WhenGetting_ThenNotFoundWithTheFixedSentence(string name, string? version)
    {
        await AddAsync(Tenant, "q", "1.0.0");

        OpenEhrResult<StoredQueryView> result = await GetAsync(Tenant, name, version);

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound("The tenant has no stored query with this name and version."));
    }

    [Fact]
    public async Task GivenAQueryOfAnotherTenant_WhenGetting_ThenNotFound()
    {
        await AddAsync(OtherTenant, "q", "1.0.0");

        (await GetAsync(Tenant, "q", "1.0.0")).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(Tenant, "q", null)).Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        (await GetAsync(OtherTenant, "q", null)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenANameThatIsNotStored_WhenGetting_ThenTheProblemNeverQuotesTheName()
    {
        OpenEhrResult<StoredQueryView> result = await GetAsync(Tenant, Marker, "1.0.0");

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldNotContain(Marker, Case.Insensitive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("aql")]
    [InlineData("a b")]
    [InlineData("a::b::c")]
    public async Task GivenAnInvalidName_WhenGetting_ThenInvalidWithTheFixedSentenceAndTheStoreIsNotRead(string name)
    {
        OpenEhrResult<StoredQueryView> result = await GetAsync(Tenant, name, "1.0.0");

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The qualified query name is not valid."]);
        _store.Gets.ShouldBe(0);
    }

    [Theory]
    [InlineData("1.2.3.4")]
    [InlineData("01")]
    [InlineData("x")]
    [InlineData("1.0.0-beta")]
    [InlineData(Marker)]
    public async Task GivenAnInvalidVersion_WhenGetting_ThenInvalidWithTheFixedSentenceAndTheStoreIsNotRead(string version)
    {
        OpenEhrResult<StoredQueryView> result = await GetAsync(Tenant, "q", version);

        OpenEhrProblem.Invalid invalid = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        invalid.Errors.ShouldBe(["The query version is not a valid SEMVER version or prefix."]);
        _store.Gets.ShouldBe(0);
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheStoredQueryPort_WhenGetting_ThenNotSupportedBeforeAnythingIsValidatedOrRead()
    {
        var templates = new CountingTemplateStore(new InMemoryOpenEhrStore());

        OpenEhrResult<StoredQueryView> result = await new GetStoredQueryHandler(templates)
            .HandleAsync(new GetStoredQueryQuery(Tenant, "aql", "x"), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage does not support stored queries."));
        templates.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheStoredQueryPort_WhenGettingWithANullName_ThenNotSupportedInsteadOfAnException()
    {
        var templates = new CountingTemplateStore(new InMemoryOpenEhrStore());

        OpenEhrResult<StoredQueryView> result = await new GetStoredQueryHandler(templates)
            .HandleAsync(new GetStoredQueryQuery(Tenant, null!, null), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage does not support stored queries."));
        templates.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullName_WhenGetting_ThenItThrowsArgumentNullException()
    {
        await Should.ThrowAsync<ArgumentNullException>(
            () => _handler.HandleAsync(new GetStoredQueryQuery(Tenant, null!, null), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(null!, CancellationToken.None));
    }

    private static string QueryFor(string version) => $"SELECT '{version}' FROM EHR e";

    private Task<OpenEhrResult<StoredQueryView>> GetAsync(TenantId tenant, string name, string? version) =>
        _handler.HandleAsync(new GetStoredQueryQuery(tenant, name, version), CancellationToken.None);

    private async Task AddAsync(TenantId tenant, string name, string version) =>
        (await _store.AddAsync(
            tenant,
            new StoredQueryRecord(QualifiedQueryName.Parse(name), QueryVersion.Parse(version), "AQL", QueryFor(version), Saved),
            CancellationToken.None)).ShouldBeTrue();
}
