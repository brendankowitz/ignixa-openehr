// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

/// <summary>The REST <c>ehr_id</c> of <see cref="ExecuteAqlQuery"/>: which queries it applies to and how it is bound.</summary>
public sealed class ExecuteAqlQueryEhrScopeTests
{
    private const string EhrIdNotApplicable =
        "ehr_id applies only to a query whose FROM starts with an EHR that names no EHR id.";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly IReadOnlyDictionary<string, object?> NoParameters = new Dictionary<string, object?>();

    private readonly ApplicationHarness _app = new();
    private readonly IAqlExecutor _executor = Substitute.For<IAqlExecutor>();
    private readonly ExecuteAqlQueryHandler _handler;

    public ExecuteAqlQueryEhrScopeTests()
    {
        _handler = new ExecuteAqlQueryHandler(_executor, _app.Store, _app.Time, new AqlGuardrails(new OpenEhrApplicationOptions()));
    }

    [Fact]
    public async Task GivenAnEhrOfTheTenant_WhenExecutingWithItsId_ThenTheQueryIsBoundToItByAnImplicitPredicate()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        AqlQuery? executed = null;
        _executor
            .ExecuteAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(call =>
            {
                executed = call.ArgAt<AqlQuery>(1);
                return new AqlExecutionResult.Rows([], []);
            });

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(
            "SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c LIMIT 5", ehr.EhrId);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Q.ShouldBe("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c LIMIT 5");
        AqlEhrIdPredicate predicate = executed.ShouldNotBeNull().From.EhrId.ShouldNotBeNull();
        predicate.IsImplicit.ShouldBeTrue();
        predicate.Value.ShouldBeOfType<AqlStringLiteral>().Value.ShouldBe(ehr.EhrId.ToString("D"));
        ExecuteAqlQueryHandlerTests.Render(executed).ShouldBe(
            $"SELECT c/uid/value FROM EHR e[ehr_id/value='{ehr.EhrId:D}'] CONTAINS COMPOSITION c LIMIT 5");
    }

    [Fact]
    public async Task GivenAQueryWhoseFromIsNotAnEhr_WhenExecutingWithAnEhrId_ThenInvalidBeforeTheEhrIsLookedUp()
    {
        // The EHR does not exist either: the query is refused for its shape first.
        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT c/uid/value FROM COMPOSITION c", Guid.NewGuid());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([EhrIdNotApplicable]);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("SELECT e/ehr_id/value FROM EHR e[ehr_id/value='7d44b88c-4199-4bad-97dc-d78268e01398']")]
    [InlineData("SELECT e/ehr_id/value FROM EHR e[ehr_id/value=$ehrId] CONTAINS COMPOSITION c")]
    public async Task GivenAQueryNamingItsOwnEhrId_WhenExecutingWithAnEhrId_ThenInvalid(string query)
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync(query, ehr.EhrId);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([EhrIdNotApplicable]);
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNoSuchEhr_WhenExecutingWithItsId_ThenEhrNotFound()
    {
        var ehrId = Guid.Parse("3f1d7c52-1b9e-4f0a-a1c2-5e6f7a8b9c0d");

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e", ehrId);

        result.Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEhrOfAnotherTenant_WhenExecutingWithItsId_ThenEhrNotFound()
    {
        EhrView other = await _app.CreateEhrAsync(ApplicationHarness.TenantB);

        OpenEhrResult<AqlResultSet> result = await ExecuteAsync("SELECT e/ehr_id/value FROM EHR e", other.EhrId);

        result.Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(other.EhrId));
        _executor.ReceivedCalls().ShouldBeEmpty();
    }

    private Task<OpenEhrResult<AqlResultSet>> ExecuteAsync(string query, Guid ehrId) =>
        _handler.HandleAsync(new ExecuteAqlQuery(Tenant, query, NoParameters, null, null, ehrId), CancellationToken.None);
}
