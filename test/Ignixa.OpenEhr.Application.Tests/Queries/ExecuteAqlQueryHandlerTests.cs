// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

public sealed class ExecuteAqlQueryHandlerTests
{
    private const string Marker = "zqmarker";
    private const string Query =
        "SELECT c/uid/value AS uid FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = $name LIMIT 20 OFFSET 2";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly IReadOnlyDictionary<string, object?> NoParameters = new Dictionary<string, object?>();

    private readonly ApplicationHarness _app = new();
    private readonly IAqlExecutor _executor = Substitute.For<IAqlExecutor>();
    private readonly ExecuteAqlQueryHandler _handler;

    public ExecuteAqlQueryHandlerTests()
    {
        _handler = new ExecuteAqlQueryHandler(_executor, _app.Store, _app.Time, new AqlGuardrails(new AqlGuardrailOptions()));
    }

    public static TheoryData<string, string> InvalidQueries() => new()
    {
        { $"SELECT {Marker}/uid/value FROM EHR e", "The AQL query is not valid (line 1, column 8)." },
        { $"SELECT {Marker}(e/ehr_id/value) FROM EHR e", "The AQL query is not valid (line 1, column 8)." },
        { $"SELECT e/ehr_id/value FROM EHR e WHERE {Marker}", "The AQL query is not valid (line 1, column 48)." },
        {
            $"SELECT e/ehr_id/value\nFROM EHR e\nWHERE e/ehr_id/value = '{Marker}' AND",
            "The AQL query is not valid (line 3, column 38)."
        },
        {
            "SELECT e/ehr_id/value FROM EHR e WHERE " + new string('(', 33) + $"e/ehr_id/value = '{Marker}'" + new string(')', 33),
            "The AQL query is not valid (line 1, column 72)."
        },
    };

    [Fact]
    public async Task GivenRowsOfEveryCellType_WhenExecuting_ThenTheResultSetCarriesThemAndTheExecutorGotTheRequestUnchanged()
    {
        _app.Time.Now = new DateTimeOffset(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero).AddTicks(5678);
        using JsonDocument json = JsonDocument.Parse("""{"a":[1,"b"]}""");
        var rows = new AqlExecutionResult.Rows(
            [
                new AqlResultColumn("null", "/c/n"),
                new AqlResultColumn("string", "/c/uid/value"),
                new AqlResultColumn("long", null),
                new AqlResultColumn("decimal", null),
                new AqlResultColumn("bool", "/c/b"),
                new AqlResultColumn("object", null),
            ],
            [[null, "text", 42L, 1.50m, true, json.RootElement.Clone()]]);
        AqlQuery? executed = null;
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(call =>
            {
                executed = call.ArgAt<AqlQuery>(1);
                return rows;
            });
        var parameters = new Dictionary<string, object?> { ["name"] = "x" };
        using var cancellation = new CancellationTokenSource();

        OpenEhrResult<AqlResultSet> result = await _handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, Query, parameters, Offset: 1, Fetch: 3, EhrId: null), cancellation.Token);

        AqlResultSet resultSet = result.Value;
        resultSet.Q.ShouldBe(Query);
        resultSet.Columns.ShouldBeSameAs(rows.Columns);
        resultSet.Rows.ShouldBeSameAs(rows.Values);
        resultSet.Offset.ShouldBe(1);
        resultSet.Fetch.ShouldBe(3);
        resultSet.Created.ShouldBe(new DateTimeOffset(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero));
        await _executor.Received(1).ExecuteAsync(Tenant, Arg.Any<AqlQuery>(), parameters, 3, 1, cancellation.Token);
        Render(executed.ShouldNotBeNull()).ShouldBe(Query);
    }

    [Fact]
    public async Task GivenRestPaging_WhenExecuting_ThenItIsPassedThroughAndTheRowsAreNotSlicedAgain()
    {
        var rows = new AqlExecutionResult.Rows([new AqlResultColumn("#0", "/e/ehr_id/value")], [["a"], ["b"], ["c"]]);
        _executor.ExecuteAsync(default, default!, default!, default, default, default).ReturnsForAnyArgs(rows);

        OpenEhrResult<AqlResultSet> result = await _handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, "SELECT e/ehr_id/value FROM EHR e", NoParameters, Offset: 5, Fetch: 10, EhrId: null),
            CancellationToken.None);

        result.Value.Rows.Count.ShouldBe(3);
        result.Value.Offset.ShouldBe(5);
        result.Value.Fetch.ShouldBe(10);
        await _executor.Received(1).ExecuteAsync(
            Tenant, Arg.Any<AqlQuery>(), NoParameters, 10, 5, CancellationToken.None);
    }

    [Fact]
    public async Task GivenAQueryTheStoreCannotExecute_WhenExecuting_ThenAQueryRefusalWithoutAFeature()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported($"The function '{Marker}' is not supported."));

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBe(new OpenEhrProblem.AqlUnsupported(Feature: null));
    }

    [Fact]
    public async Task GivenARefusalWithAPublicFeature_WhenExecuting_ThenTheFeatureIsNamedWithoutTheReason()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported(Marker) { Feature = AqlFeature.OrderBy, IsFeaturePublic = true });

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBe(new OpenEhrProblem.AqlUnsupported(AqlFeature.OrderBy));
    }

    [Fact]
    public async Task GivenARefusalWithAFeatureThatIsNotPublic_WhenExecuting_ThenNoFeatureIsNamed()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported(Marker) { Feature = AqlFeature.PathComparison });

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBe(new OpenEhrProblem.AqlUnsupported(Feature: null));
    }

    [Fact]
    public async Task GivenARefusalWithAReasonCode_WhenExecuting_ThenTheCodeIsKeptWithoutTheReason()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported(Marker) { ReasonCode = AqlUnsupportedReason.Containment });

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBe(new OpenEhrProblem.AqlUnsupported(Feature: null, AqlUnsupportedReason.Containment));
    }

    [Fact]
    public async Task GivenAResultAboveTheStoresLimit_WhenExecuting_ThenInvalidWithTheFixedLimitSentence()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported(Marker) { IsResultLimit = true });

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["The result of the AQL query is above this server's row or size limit; select fewer or smaller values, or page with a smaller LIMIT or fetch."]);
    }

    [Fact]
    public async Task GivenAStoreThatExecutesNoAql_WhenExecuting_ThenNotSupportedWithTheFixedSentence()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported(Marker) { Scope = AqlNotSupportedScope.Store });

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage does not execute AQL queries."));
    }

    [Fact]
    public async Task GivenAStoreThatIsBusy_WhenExecuting_ThenServiceUnavailableWithTheFixedSentence()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.Busy());

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBe(new OpenEhrProblem.ServiceUnavailable("The server cannot run the query now; retry later."));
    }

    [Fact]
    public async Task GivenAQueryTheStoreStoppedAtItsTimeLimit_WhenExecuting_ThenServiceUnavailableWithItsOwnFixedSentence()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.TimedOut());

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e");

        result.Problem.ShouldBe(new OpenEhrProblem.ServiceUnavailable(
            "The server stopped the AQL query at its time limit; narrow the query, or retry later."));
    }

    [Fact]
    public async Task GivenANotSupportedResultWithAnUndefinedScope_WhenExecuting_ThenItThrows()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.NotSupported(Marker) { Scope = (AqlNotSupportedScope)7 });

        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            () => ExecuteAsync("SELECT e/ehr_id/value FROM EHR e"));

        exception.Message.ShouldNotContain(Marker);
    }

    [Theory]
    [MemberData(nameof(InvalidQueries))]
    public async Task GivenAQueryThatDoesNotParse_WhenExecuting_ThenInvalidNamingOnlyThePositionOfTheFirstIssue(
        string query, string expected)
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(query);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([expected]);
        expected.ShouldNotContain(Marker);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAQueryWithSeveralIssues_WhenExecuting_ThenInvalidNamingThePositionOfTheFirstIssueOnly()
    {
        // Two undefined variables, at columns 8 and 27: the parser reports both, in this order.
        const string TwoIssues = "SELECT zqfirst/uid/value, zqsecond/uid/value FROM EHR e";
        AqlParseResult parsed = AqlParser.Parse(TwoIssues);
        parsed.Issues.Select(issue => (issue.Position.Line, issue.Position.Column)).ShouldBe([(1, 8), (1, 27)]);

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(TwoIssues);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The AQL query is not valid (line 1, column 8)."]);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAQueryLongerThanTheParserAccepts_WhenExecuting_ThenInvalidAtTheStart()
    {
        string query = "SELECT e/ehr_id/value FROM EHR e" + new string(' ', 65_537 - 32);

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(query);

        query.Length.ShouldBe(65_537);
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The AQL query is not valid (line 1, column 1)."]);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(null, -1)]
    [InlineData(-1, -1)]
    public async Task GivenNegativePaging_WhenExecuting_ThenInvalidAndTheExecutorIsNotCalled(int? offset, int? fetch)
    {
        OpenEhrResult<AqlResultSet> result = await _handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, "SELECT e/ehr_id/value FROM EHR e", NoParameters, offset, fetch, EhrId: null),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["offset and fetch must not be negative."]);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenACanceledToken_WhenExecuting_ThenItThrowsBeforeTheExecutorIsCalled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, "SELECT e/ehr_id/value FROM EHR e", NoParameters, null, null, EhrId: null),
            cancellation.Token));

        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullQueryTextOrParameters_WhenExecuting_ThenItThrows()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, null!, NoParameters, null, null, null), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, "SELECT e/ehr_id/value FROM EHR e", null!, null, null, null), CancellationToken.None));
    }

    [Fact]
    public async Task GivenTheInMemoryStore_WhenExecutingAValidQuery_ThenNotSupported()
    {
        OpenEhrResult<AqlResultSet> result = await _app.ExecuteAqlQuery.HandleAsync(
            new ExecuteAqlQuery(Tenant, "SELECT e/ehr_id/value FROM EHR e", NoParameters, null, null, null),
            CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage does not execute AQL queries."));
    }

    internal static string Render(AqlQuery query) =>
        $"{query.Select} FROM {query.From}"
        + (query.Where is null ? string.Empty : $" WHERE {query.Where}")
        + (query.OrderBy.IsEmpty ? string.Empty : $" ORDER BY {string.Join(", ", query.OrderBy)}")
        + (query.Limit is null ? string.Empty : $" LIMIT {query.Limit}")
        + (query.Offset is null ? string.Empty : $" OFFSET {query.Offset}");

    private Task<OpenEhrResult<AqlResultSet>> ExecuteAsync(string query) =>
        _handler.HandleAsync(new ExecuteAqlQuery(Tenant, query, NoParameters, null, null, null), CancellationToken.None);
}
