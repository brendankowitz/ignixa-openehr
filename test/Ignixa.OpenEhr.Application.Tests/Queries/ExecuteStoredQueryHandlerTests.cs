// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

public sealed class ExecuteStoredQueryHandlerTests
{
    private const string Marker = "zqmarker";
    private const string Stored = "SELECT e/ehr_id/value FROM EHR e WHERE e/ehr_id/value = $id";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly TenantId OtherTenant = ApplicationHarness.TenantB;
    private static readonly DateTimeOffset Saved = new(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);
    private static readonly IReadOnlyDictionary<string, object?> NoParameters = new Dictionary<string, object?>();

    private readonly ScriptedStoredQueryStore _store = new();
    private readonly IRequestHandler<ExecuteAqlQuery, OpenEhrResult<AqlResultSet>> _adHoc =
        Substitute.For<IRequestHandler<ExecuteAqlQuery, OpenEhrResult<AqlResultSet>>>();

    private readonly ExecuteStoredQueryHandler _handler;

    public ExecuteStoredQueryHandlerTests()
    {
        _handler = new ExecuteStoredQueryHandler(_store, _adHoc);
    }

    [Fact]
    public async Task GivenAStoredQuery_WhenExecuting_ThenTheAdHocHandlerRunsTheStoredTextWithEverythingElsePassedThrough()
    {
        await AddAsync(Tenant, "org.openehr::compositions", "1.0.0", Stored);
        EchoAdHocQuery();
        var parameters = new Dictionary<string, object?> { ["id"] = "x" };
        var ehrId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();

        OpenEhrResult<AqlResultSet> result = await _handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, "org.openehr::compositions", "1.0.0", parameters, Offset: 2, Fetch: 3, EhrId: ehrId),
            cancellation.Token);

        await _adHoc.Received(1).HandleAsync(
            new ExecuteAqlQuery(Tenant, Stored, parameters, 2, 3, ehrId), cancellation.Token);
        result.Value.Q.ShouldBe(Stored);
        result.Value.Name.ShouldBe("org.openehr::compositions");
    }

    [Fact]
    public async Task GivenTheAdHocResult_WhenExecuting_ThenOnlyTheNameIsAddedToIt()
    {
        await AddAsync(Tenant, "q", "1.0.0", Stored);
        AqlResultSet adHoc = Result(Stored) with { Offset = 4, Fetch = 5 };
        _adHoc.HandleAsync(default!, default).ReturnsForAnyArgs(new OpenEhrResult<AqlResultSet>(adHoc));

        AqlResultSet result = (await ExecuteAsync(Tenant, "q", "1.0.0")).Value;

        result.ShouldBe(adHoc with { Name = "q" });
        result.Rows.ShouldBeSameAs(adHoc.Rows);
        result.Columns.ShouldBeSameAs(adHoc.Columns);
    }

    [Theory]
    [InlineData(null, "10.0.0")]
    [InlineData("", "10.0.0")]
    [InlineData("1", "1.10.0")]
    [InlineData("1.0", "1.0.10")]
    [InlineData("1.0.9", "1.0.9")]
    public async Task GivenSeveralVersions_WhenExecuting_ThenTheExactOrLatestMatchingVersionsTextRuns(string? version, string expected)
    {
        EchoAdHocQuery();
        foreach (string stored in (string[])["1.0.0", "1.0.9", "1.0.10", "1.10.0", "10.0.0"])
        {
            await AddAsync(Tenant, "q", stored, $"SELECT '{stored}' FROM EHR e");
        }

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(Tenant, "q", version);

        result.Value.Q.ShouldBe($"SELECT '{expected}' FROM EHR e");
    }

    [Theory]
    [InlineData("unknown", "1.0.0")]
    [InlineData("q", "1.0.1")]
    [InlineData("q", "2")]
    [InlineData("Q", null)]
    public async Task GivenNoMatchingStoredQuery_WhenExecuting_ThenNotFoundAndNothingRuns(string name, string? version)
    {
        await AddAsync(Tenant, "q", "1.0.0", Stored);

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(Tenant, name, version);

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound("The tenant has no stored query with this name and version."));
        _adHoc.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANameThatIsNotStored_WhenExecuting_ThenTheProblemNeverQuotesTheName()
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(Tenant, Marker, "1.0.0");

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>().Message.ShouldNotContain(Marker, Case.Insensitive);
    }

    [Fact]
    public async Task GivenAQueryOfAnotherTenant_WhenExecuting_ThenNotFound()
    {
        await AddAsync(OtherTenant, "q", "1.0.0", Stored);

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(Tenant, "q", null);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotFound>();
        _adHoc.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("aql", "1.0.0", "The qualified query name is not valid.")]
    [InlineData("a b", null, "The qualified query name is not valid.")]
    [InlineData("q", "1.2.3.4", "The query version is not a valid SEMVER version or prefix.")]
    [InlineData("q", Marker, "The query version is not a valid SEMVER version or prefix.")]
    public async Task GivenAnInvalidNameOrVersion_WhenExecuting_ThenInvalidWithTheFixedSentenceAndNothingRuns(string name, string? version, string expected)
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(Tenant, name, version);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([expected]);
        _store.Gets.ShouldBe(0);
        _adHoc.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheStoredQueryPort_WhenExecuting_ThenNotSupportedBeforeAnythingIsValidatedReadOrRun()
    {
        var templates = new CountingTemplateStore(new InMemoryOpenEhrStore());

        OpenEhrResult<AqlResultSet> result = await new ExecuteStoredQueryHandler(templates, _adHoc)
            .HandleAsync(new ExecuteStoredQuery(Tenant, "aql", "x", NoParameters, null, null, null), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage does not support stored queries."));
        templates.Reads.ShouldBeEmpty();
        _adHoc.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheAdHocHandlerRefusesTheStoredText_WhenExecuting_ThenItsProblemIsReturnedUnchanged()
    {
        await AddAsync(Tenant, "q", "1.0.0", Stored);
        var problem = new OpenEhrProblem.Invalid(["The AQL query uses a construct, value or result size this server cannot execute."]);
        _adHoc.HandleAsync(default!, default).ReturnsForAnyArgs(new OpenEhrResult<AqlResultSet>(problem));

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(Tenant, "q", null);

        result.Problem.ShouldBeSameAs(problem);
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheStoredQueryPort_WhenExecutingWithNullFields_ThenNotSupportedInsteadOfAnException()
    {
        var templates = new CountingTemplateStore(new InMemoryOpenEhrStore());
        var handler = new ExecuteStoredQueryHandler(templates, _adHoc);

        OpenEhrResult<AqlResultSet> noName = await handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, null!, null, NoParameters, null, null, null), CancellationToken.None);
        OpenEhrResult<AqlResultSet> noParameters = await handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, "q", null, null!, null, null, null), CancellationToken.None);

        string notSupported = "This server's storage does not support stored queries.";
        noName.Problem.ShouldBe(new OpenEhrProblem.NotSupported(notSupported));
        noParameters.Problem.ShouldBe(new OpenEhrProblem.NotSupported(notSupported));
        templates.Reads.ShouldBeEmpty();
        _adHoc.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNullArguments_WhenExecuting_ThenItThrowsArgumentNullException()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(
            () => _handler.HandleAsync(new ExecuteStoredQuery(Tenant, null!, null, NoParameters, null, null, null), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(
            () => _handler.HandleAsync(new ExecuteStoredQuery(Tenant, "q", null, null!, null, null, null), CancellationToken.None));
    }

    [Fact]
    public async Task GivenTheRealAdHocHandler_WhenExecutingAStoredQuery_ThenItsOwnChecksAndMappingApply()
    {
        var app = new ApplicationHarness();
        var executor = Substitute.For<IAqlExecutor>();
        executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported("detail") { Scope = AqlNotSupportedScope.Store });
        ExecuteStoredQueryHandler handler = StoredHandlerOver(app, executor, new OpenEhrApplicationOptions());
        await AddAsync(app.Store, Tenant, "q", "1.0.0", "SELECT e/ehr_id/value FROM EHR e");

        OpenEhrResult<AqlResultSet> unsupported = await handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, "q", null, NoParameters, null, null, null), CancellationToken.None);
        OpenEhrResult<AqlResultSet> unknownEhr = await handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, "q", null, NoParameters, null, null, Guid.NewGuid()), CancellationToken.None);
        OpenEhrResult<AqlResultSet> negative = await handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, "q", null, NoParameters, -1, null, null), CancellationToken.None);

        unsupported.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage does not execute AQL queries."));
        unknownEhr.Problem.ShouldBeOfType<OpenEhrProblem.EhrNotFound>();
        negative.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["offset and fetch must not be negative."]);
    }

    [Fact]
    public async Task GivenAStoredQueryThatDoesNotParse_WhenExecuting_ThenInvalidWithTheLineAndColumnSentence()
    {
        // A store may hold text the parser of today refuses (it was stored by an older server): the ad-hoc check answers.
        var app = new ApplicationHarness();
        var executor = Substitute.For<IAqlExecutor>();
        ExecuteStoredQueryHandler handler = StoredHandlerOver(app, executor, new OpenEhrApplicationOptions());
        await AddAsync(app.Store, Tenant, "q", "1.0.0", $"SELECT {Marker}/uid/value FROM EHR e");

        OpenEhrResult<AqlResultSet> result = await handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, "q", null, NoParameters, null, null, null), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The AQL query is not valid (line 1, column 8)."]);
        executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheGuardrails_WhenExecutingAStoredQuery_ThenTheyApplyAsToAnAdHocQuery()
    {
        var app = new ApplicationHarness();
        var executor = Substitute.For<IAqlExecutor>();
        executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.Rows([new AqlResultColumn("#0", "/e/ehr_id/value")], []));
        var options = new OpenEhrApplicationOptions { AqlDefaultFetch = 7, AqlMaxFetch = 10, AqlMaxLimit = 100 };
        ExecuteStoredQueryHandler handler = StoredHandlerOver(app, executor, options);
        await AddAsync(app.Store, Tenant, "bare", "1.0.0", "SELECT e/ehr_id/value FROM EHR e");
        await AddAsync(app.Store, Tenant, "limited", "1.0.0", "SELECT e/ehr_id/value FROM EHR e LIMIT 20");
        await AddAsync(app.Store, Tenant, "huge", "1.0.0", "SELECT e/ehr_id/value FROM EHR e LIMIT 101");

        AqlResultSet defaulted = (await Run(handler, "bare", fetch: null)).Value;
        AqlResultSet limited = (await Run(handler, "limited", fetch: null)).Value;
        OpenEhrResult<AqlResultSet> tooMany = await Run(handler, "bare", fetch: 11);
        OpenEhrResult<AqlResultSet> tooLong = await Run(handler, "huge", fetch: null);

        defaulted.Fetch.ShouldBe(7);
        limited.Fetch.ShouldBeNull();
        tooMany.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["fetch exceeds this server's maximum of 10."]);
        tooLong.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The query's LIMIT exceeds this server's maximum of 100."]);
        await executor.Received(1).ExecuteAsync(Tenant, Arg.Any<AqlQuery>(), NoParameters, 7, null, CancellationToken.None);
    }

    [Fact]
    public async Task GivenAStoredQueryResult_WhenWrittenAsJson_ThenTheQualifiedNameIsTheTopLevelName()
    {
        var app = new ApplicationHarness();
        var executor = Substitute.For<IAqlExecutor>();
        executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.Rows([new AqlResultColumn("#0", "/e/ehr_id/value")], [["a"]]));
        ExecuteStoredQueryHandler handler = StoredHandlerOver(app, executor, new OpenEhrApplicationOptions());
        await AddAsync(app.Store, Tenant, "org.openehr::ehrs", "2.1.0", "SELECT e/ehr_id/value FROM EHR e");

        AqlResultSet result = (await handler.HandleAsync(
            new ExecuteStoredQuery(Tenant, "org.openehr::ehrs", "2", NoParameters, null, null, null), CancellationToken.None)).Value;
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            AqlResultSetJson.Write(writer, result);
        }

        using JsonDocument json = JsonDocument.Parse(stream.ToArray());
        json.RootElement.GetProperty("name").GetString().ShouldBe("org.openehr::ehrs");
        json.RootElement.GetProperty("q").GetString().ShouldBe("SELECT e/ehr_id/value FROM EHR e");
    }

    // Configured only by the tests that need it: calling the substitute again to reconfigure it would run this callback.
    private void EchoAdHocQuery() =>
        _adHoc.HandleAsync(default!, default).ReturnsForAnyArgs(call => new OpenEhrResult<AqlResultSet>(Result(call.Arg<ExecuteAqlQuery>().Q)));

    private static AqlResultSet Result(string q) =>
        new(q, [new AqlResultColumn("#0", "/e/ehr_id/value")], [["a"]], null, null, Saved);

    private static ExecuteStoredQueryHandler StoredHandlerOver(ApplicationHarness app, IAqlExecutor executor, OpenEhrApplicationOptions options) =>
        new(app.Store, new ExecuteAqlQueryHandler(executor, app.Store, app.Time, new AqlGuardrails(options)));

    private static async Task AddAsync(IStoredQueryStore store, TenantId tenant, string name, string version, string q) =>
        (await store.AddAsync(
            tenant,
            new StoredQueryRecord(QualifiedQueryName.Parse(name), QueryVersion.Parse(version), "AQL", q, Saved),
            CancellationToken.None)).ShouldBeTrue();

    private Task<OpenEhrResult<AqlResultSet>> ExecuteAsync(TenantId tenant, string name, string? version) =>
        _handler.HandleAsync(new ExecuteStoredQuery(tenant, name, version, NoParameters, null, null, null), CancellationToken.None);

    private Task AddAsync(TenantId tenant, string name, string version, string q) =>
        AddAsync((IStoredQueryStore)_store, tenant, name, version, q);

    private static Task<OpenEhrResult<AqlResultSet>> Run(ExecuteStoredQueryHandler handler, string name, int? fetch) =>
        handler.HandleAsync(new ExecuteStoredQuery(Tenant, name, null, NoParameters, null, fetch, null), CancellationToken.None);
}
