// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

/// <summary>
/// The AQL guardrails of <see cref="OpenEhrApplicationOptions"/> as <see cref="ExecuteAqlQueryHandler"/> applies them:
/// after the paging check and the parse, before the EHR scoping and the executor.
/// </summary>
public sealed class ExecuteAqlQueryGuardrailsTests
{
    private const string NoLimit = "SELECT e/ehr_id/value FROM EHR e";
    private const string Limit = "SELECT e/ehr_id/value FROM EHR e LIMIT 20";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly IReadOnlyDictionary<string, object?> NoParameters = new Dictionary<string, object?>();

    private readonly ApplicationHarness _app = new();
    private readonly IAqlExecutor _executor = Substitute.For<IAqlExecutor>();

    public ExecuteAqlQueryGuardrailsTests()
    {
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(new AqlExecutionResult.Rows([new AqlResultColumn("#0", "/e/ehr_id/value")], []));
    }

    [Fact]
    public async Task GivenNoGuardrails_WhenExecutingWithoutFetch_ThenNoFetchIsApplied()
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(new OpenEhrApplicationOptions(), NoLimit, fetch: null);

        result.Value.Fetch.ShouldBeNull();
        await _executor.Received(1).ExecuteAsync(Tenant, Arg.Any<AqlQuery>(), NoParameters, null, null, CancellationToken.None);
    }

    [Fact]
    public async Task GivenADefaultFetch_WhenTheRequestHasNoFetchAndTheQueryNoLimit_ThenTheDefaultIsAppliedAndReported()
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(new OpenEhrApplicationOptions { AqlDefaultFetch = 50 }, NoLimit, fetch: null, offset: 3);

        result.Value.Fetch.ShouldBe(50);
        result.Value.Offset.ShouldBe(3);
        await _executor.Received(1).ExecuteAsync(Tenant, Arg.Any<AqlQuery>(), NoParameters, 50, 3, CancellationToken.None);
    }

    [Fact]
    public async Task GivenADefaultFetch_WhenTheRequestHasAFetch_ThenTheRequestsFetchIsKept()
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(new OpenEhrApplicationOptions { AqlDefaultFetch = 50 }, NoLimit, fetch: 5);

        result.Value.Fetch.ShouldBe(5);
        await _executor.Received(1).ExecuteAsync(Tenant, Arg.Any<AqlQuery>(), NoParameters, 5, null, CancellationToken.None);
    }

    [Fact]
    public async Task GivenADefaultFetch_WhenTheQueryHasALimit_ThenNoDefaultIsApplied()
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(new OpenEhrApplicationOptions { AqlDefaultFetch = 50 }, Limit, fetch: null);

        result.Value.Fetch.ShouldBeNull();
        await _executor.Received(1).ExecuteAsync(Tenant, Arg.Any<AqlQuery>(), NoParameters, null, null, CancellationToken.None);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(99, true)]
    [InlineData(101, false)]
    [InlineData(int.MaxValue, false)]
    public async Task GivenAMaximumFetch_WhenTheRequestsFetchIsAboveIt_ThenInvalidWithTheFixedSentenceAndNothingRuns(int fetch, bool accepted)
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(new OpenEhrApplicationOptions { AqlMaxFetch = 100 }, NoLimit, fetch);

        if (accepted)
        {
            result.Value.Fetch.ShouldBe(fetch);
            return;
        }

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["fetch exceeds this server's maximum of 100."]);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAMaximumFetch_WhenTheRequestHasNoFetch_ThenNoFetchIsApplied()
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(new OpenEhrApplicationOptions { AqlMaxFetch = 100 }, NoLimit, fetch: null);

        result.Value.Fetch.ShouldBeNull();
    }

    [Theory]
    [InlineData("SELECT e/ehr_id/value FROM EHR e LIMIT 1000", true)]
    [InlineData("SELECT e/ehr_id/value FROM EHR e LIMIT 1", true)]
    [InlineData("SELECT e/ehr_id/value FROM EHR e LIMIT 1001", false)]
    [InlineData("SELECT e/ehr_id/value FROM EHR e LIMIT 2147483647 OFFSET 5", false)]
    [InlineData("SELECT e/ehr_id/value FROM EHR e", true)]
    public async Task GivenAMaximumLimit_WhenTheQueryLimitIsAboveIt_ThenInvalidWithTheFixedSentenceAndNothingRuns(string q, bool accepted)
    {
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(new OpenEhrApplicationOptions { AqlMaxLimit = 1000 }, q, fetch: null);

        if (accepted)
        {
            result.IsSuccess.ShouldBeTrue();
            return;
        }

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The query's LIMIT exceeds this server's maximum of 1000."]);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAllGuardrails_WhenTheDefaultAppliesAtTheMaximum_ThenItIsAccepted()
    {
        var options = new OpenEhrApplicationOptions { AqlDefaultFetch = 100, AqlMaxFetch = 100, AqlMaxLimit = 100 };

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(options, NoLimit, fetch: null);

        result.Value.Fetch.ShouldBe(100);
    }

    [Fact]
    public async Task GivenGuardrailsAndAnInvalidQuery_WhenFetchIsAboveTheMaximum_ThenTheParseProblemComesFirst()
    {
        var options = new OpenEhrApplicationOptions { AqlMaxFetch = 10 };

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(options, "SELECT FROM", fetch: 11);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.Single().ShouldStartWith("The AQL query is not valid");
    }

    [Fact]
    public async Task GivenGuardrails_WhenPagingIsNegative_ThenTheNegativePagingProblemComesFirst()
    {
        var options = new OpenEhrApplicationOptions { AqlMaxFetch = 10 };

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(options, NoLimit, fetch: -1);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["offset and fetch must not be negative."]);
    }

    [Fact]
    public async Task GivenAGuardrailViolationAndAnUnknownEhr_WhenExecuting_ThenTheGuardrailProblemComesBeforeTheEhrLookup()
    {
        var options = new OpenEhrApplicationOptions { AqlMaxFetch = 10 };
        var handler = new ExecuteAqlQueryHandler(_executor, _app.Store, _app.Time, new AqlGuardrails(options));

        OpenEhrResult<AqlResultSet> result = await handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, NoLimit, NoParameters, Offset: null, Fetch: 11, EhrId: Guid.NewGuid()),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["fetch exceeds this server's maximum of 10."]);
    }

    [Fact]
    public async Task GivenADefaultFetchAndAnEhrId_WhenExecuting_ThenTheDefaultAppliesToTheScopedQuery()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        var handler = new ExecuteAqlQueryHandler(
            _executor, _app.Store, _app.Time, new AqlGuardrails(new OpenEhrApplicationOptions { AqlDefaultFetch = 7 }));

        OpenEhrResult<AqlResultSet> result = await handler.HandleAsync(
            new ExecuteAqlQuery(Tenant, NoLimit, NoParameters, Offset: null, Fetch: null, EhrId: ehr.EhrId),
            CancellationToken.None);

        result.Value.Fetch.ShouldBe(7);
        await _executor.Received(1).ExecuteAsync(Tenant, Arg.Any<AqlQuery>(), NoParameters, 7, null, CancellationToken.None);
    }

    private Task<OpenEhrResult<AqlResultSet>> ExecuteAsync(
        OpenEhrApplicationOptions options, string q, int? fetch, int? offset = null) =>
        new ExecuteAqlQueryHandler(_executor, _app.Store, _app.Time, new AqlGuardrails(options)).HandleAsync(
            new ExecuteAqlQuery(Tenant, q, NoParameters, offset, fetch, EhrId: null), CancellationToken.None);
}
