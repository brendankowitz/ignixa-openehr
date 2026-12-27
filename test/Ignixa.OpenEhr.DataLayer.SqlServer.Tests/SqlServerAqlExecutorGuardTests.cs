// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;
using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// What <see cref="SqlServerAqlExecutor"/> decides before it connects: argument and option validation, cancellation,
/// and queries it cannot run, which are reported as <see cref="AqlExecutionResult.NotSupported"/> without resolving a
/// connection string.
/// </summary>
public sealed class SqlServerAqlExecutorGuardTests
{
    private const string Bp = AqlTestData.BloodPressure;
    private const string Item = "o/data[at0001]/events[at0006]/data[at0003]/items[at0004]";

    private static readonly TenantId Tenant = new(1);

    private int _resolverCalls;

    [Fact]
    public void GivenNullResolver_WhenConstructing_ThenThrows() =>
        Should.Throw<ArgumentNullException>(() => new SqlServerAqlExecutor(null!));

    [Theory]
    [InlineData(0, 1, 30)]
    [InlineData(-1, 1, 30)]
    [InlineData(int.MaxValue, 1, 30)]
    [InlineData(1, 0, 30)]
    [InlineData(1, -1, 30)]
    [InlineData(1, 1, 0)]
    [InlineData(1, 1, -1)]
    public void GivenNonPositiveOrUnboundedLimit_WhenSettingOptions_ThenThrows(int maxRows, int maxResultBytes, int timeoutSeconds) =>
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions
        {
            MaxRows = maxRows,
            MaxResultBytes = maxResultBytes,
            CommandTimeout = TimeSpan.FromSeconds(timeoutSeconds),
        });

    [Fact]
    public void GivenInfiniteOrOverlongTimeout_WhenSettingOptions_ThenThrows()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { CommandTimeout = Timeout.InfiniteTimeSpan });
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { CommandTimeout = TimeSpan.FromSeconds(int.MaxValue) + TimeSpan.FromSeconds(1) });
    }

    [Fact]
    public void GivenDefaults_WhenCreatingOptions_ThenLimitsAreThousandRowsEightMebibytesAndAFiniteTimeout()
    {
        var options = new SqlServerAqlOptions();

        options.MaxRows.ShouldBe(1000);
        options.MaxResultBytes.ShouldBe(8 * 1024 * 1024);
        options.CommandTimeout.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void GivenDefaults_WhenCreatingOptions_ThenAdmissionAllowsSixteenGlobalFourPerTenantAndWaits250Milliseconds()
    {
        var options = new SqlServerAqlOptions();

        options.MaxConcurrentQueries.ShouldBe(16);
        options.MaxConcurrentQueriesPerTenant.ShouldBe(4);
        options.AdmissionWaitTimeout.ShouldBe(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void GivenPositiveAdmissionOverrides_WhenCreatingOptions_ThenValuesArePreserved()
    {
        var options = new SqlServerAqlOptions
        {
            MaxConcurrentQueries = 2,
            MaxConcurrentQueriesPerTenant = 3,
            AdmissionWaitTimeout = TimeSpan.FromTicks(1),
        };

        options.MaxConcurrentQueries.ShouldBe(2);
        options.MaxConcurrentQueriesPerTenant.ShouldBe(3);
        options.AdmissionWaitTimeout.ShouldBe(TimeSpan.FromTicks(1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenNonPositiveConcurrency_WhenSettingAdmissionOptions_ThenEachLimitIsRejected(int limit)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { MaxConcurrentQueries = limit });
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { MaxConcurrentQueriesPerTenant = limit });
    }

    [Fact]
    public void GivenNonPositiveWait_WhenSettingAdmissionOptions_ThenZeroAndInfiniteAreRejected()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { AdmissionWaitTimeout = TimeSpan.Zero });
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { AdmissionWaitTimeout = Timeout.InfiniteTimeSpan });
    }

    [Fact]
    public void GivenTheExpressionServicesLimitError_WhenClassifying_ThenItIsAFixedNotSupportedReason()
    {
        string? reason = SqlServerAqlExecutor.DescribeQueryLimit(8632);

        reason.ShouldNotBeNull();
        reason.ShouldContain("too complex");
        reason.ShouldNotContain("8632");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(245)]
    [InlineData(1205)]
    [InlineData(8623)]
    [InlineData(-2)]
    public void GivenAnyOtherSqlError_WhenClassifying_ThenItIsNotALimit(int errorNumber) =>
        SqlServerAqlExecutor.DescribeQueryLimit(errorNumber).ShouldBeNull();

    [Fact]
    public async Task GivenDefaultTenant_WhenExecuting_ThenThrowsWithoutResolving()
    {
        await Should.ThrowAsync<ArgumentException>(() => ExecuteAsync("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c", tenant: default(TenantId)));

        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenNegativeFetchOrOffset_WhenExecuting_ThenThrowsWithoutResolving()
    {
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => ExecuteAsync("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c", fetch: -1));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => ExecuteAsync("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c", offset: -1));

        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenCancelledToken_WhenExecuting_ThenThrowsWithoutResolving()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            ExecuteAsync("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c", cancellationToken: cancelled.Token));

        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenCancellationDuringMatchesLowering_WhenExecuting_ThenNoMoreValuesAreRead()
    {
        using var source = new CancellationTokenSource();
        var parameters = new CancellingParameters(source);

        OperationCanceledException error = await Should.ThrowAsync<OperationCanceledException>(() => ExecuteAsync(
            "SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {$first, $second}",
            parameters,
            fetch: 0,
            cancellationToken: source.Token));

        error.CancellationToken.ShouldBe(source.Token);
        parameters.Lookups.ShouldBe(["first"]);
        _resolverCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(" LIMIT 2", null)]
    [InlineData(" LIMIT 2", 2)]
    public async Task GivenExplicitFetchAboveRowCap_WhenExecuting_ThenNotSupportedWithoutResolving(string window, int? offset)
    {
        AqlExecutionResult result = await ExecuteAsync(
            "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c" + window,
            fetch: 11,
            offset: offset,
            options: new SqlServerAqlOptions { MaxRows = 10 });

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Reason.ShouldContain("10");
        refused.IsResultLimit.ShouldBeTrue();
        _resolverCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c", 1, 128, 32, 64, "containment nodes")]
    [InlineData("SELECT c/name/value FROM COMPOSITION c", 48, 3, 32, 64, "join work")]
    [InlineData("SELECT o/data[at0001]/origin/value FROM OBSERVATION o", 48, 4, 32, 64, "join work")]
    [InlineData("SELECT c/name/value FROM COMPOSITION c ORDER BY c/name/value", 48, 128, 1, 64, "projected paths")]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {'alpha', 'beta'}", 48, 128, 32, 1, "predicate terms")]
    [InlineData("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value MATCHES {'alpha', 'beta'}", 48, 7, 32, 64, "join work")]
    public async Task GivenSmallQueryOverConfiguredShapeBudget_WhenExecuting_ThenRefusesBeforeResolving(
        string aql, int nodes, int joins, int paths, int terms, string budget)
    {
        var options = new SqlServerAqlOptions
        {
            MaxContainmentNodes = nodes,
            MaxJoinUnits = joins,
            MaxProjectedPaths = paths,
            MaxPredicateTerms = terms,
        };
        var executor = new SqlServerAqlExecutor(_ => throw new InvalidOperationException("The resolver must not run."), options);

        AqlExecutionResult result = await executor.ExecuteAsync(
            Tenant, AqlTestData.Parse(aql), new Dictionary<string, object?>(), null, null, CancellationToken.None);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldBe($"The AQL query exceeds the SQL shape budget for {budget}.");
    }

    [Fact]
    public async Task GivenDirectAstWithBooleanGroup_WhenOverContainmentBudget_ThenGroupAndBranchesAreCounted()
    {
        AqlQuery clean = AqlTestData.Parse("SELECT c/name/value FROM COMPOSITION c");
        AqlPosition p = AqlPosition.None;
        AqlClassExpression Witness(string type) => new(type, null, null, null, null, p);
        var from = new AqlClassExpression(
            "COMPOSITION", "c", null, null, new AqlContainmentOr([Witness("OBSERVATION"), Witness("EVALUATION")], p), p);
        var executor = new SqlServerAqlExecutor(
            _ => throw new InvalidOperationException("The resolver must not run."), new SqlServerAqlOptions { MaxContainmentNodes = 3 });

        AqlExecutionResult result = await executor.ExecuteAsync(
            Tenant, clean.WithFrom(from), new Dictionary<string, object?>(), null, null, CancellationToken.None);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldBe("The AQL query exceeds the SQL shape budget for containment nodes.");
    }

    [Fact]
    public void GivenNonPositiveShapeBudgets_WhenSettingOptions_ThenThrows()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { MaxContainmentNodes = 0 });
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { MaxJoinUnits = -1 });
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { MaxProjectedPaths = 0 });
        Should.Throw<ArgumentOutOfRangeException>(() => new SqlServerAqlOptions { MaxPredicateTerms = -1 });
    }

    [Fact]
    public async Task GivenShapeExactlyAtTheBudget_WhenExecutingAnEmptyWindow_ThenReturnsUnchangedColumns()
    {
        var options = new SqlServerAqlOptions
        {
            MaxContainmentNodes = 1,
            MaxJoinUnits = 6,
            MaxProjectedPaths = 1,
            MaxPredicateTerms = 1,
        };
        AqlExecutionResult result = await ExecuteAsync(
            "SELECT c/name/value AS n FROM COMPOSITION c WHERE c/name/value = 'alpha'",
            fetch: 0,
            options: options);

        AqlExecutionResult.Rows rows = result.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns.ShouldBe([new AqlResultColumn("n", "/name/value")]);
        rows.Values.ShouldBeEmpty();
        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenDirectAstWithNestedNot_WhenOverFixedDepthCeiling_ThenRefusesEvenForAnEmptyWindow()
    {
        AqlQuery clean = AqlTestData.Parse("SELECT c/name/value FROM COMPOSITION c WHERE c/name/value = 'alpha'");
        AqlCondition where = clean.Where!;
        for (int i = 0; i < 24; i++)
        {
            where = new AqlNot(where, AqlPosition.None);
        }

        var query = new AqlQuery(clean.Select, clean.From, where, [], null, null, AqlPosition.None);

        AqlExecutionResult result = await ExecuteAsync(query, fetch: 0);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldBe("The AQL query exceeds the SQL shape budget for nesting depth.");
        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenEmptyWindow_WhenExecuting_ThenNoRowsWithoutResolving()
    {
        AqlExecutionResult result = await ExecuteAsync("SELECT c/name/value AS n FROM EHR e CONTAINS COMPOSITION c LIMIT 2", offset: 2);

        AqlExecutionResult.Rows rows = result.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns.ShouldBe([new AqlResultColumn("n", "/name/value")]);
        rows.Values.ShouldBeEmpty();
        _resolverCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("SELECT o1/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS (OBSERVATION o1[" + Bp + "] OR OBSERVATION o2)", "OR")]
    [InlineData("SELECT e FROM EHR e", "EHR")]
    [InlineData("SELECT e/ehr_status/other_details/items FROM EHR e", "other_details/items")]
    [InlineData("SELECT v/data/name/value FROM EHR e CONTAINS VERSION v", "data")]
    [InlineData("SELECT n/name/value FROM EHR e CONTAINS LOCATABLE n", "LOCATABLE")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS FOLDER f", "FOLDER")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS COMPOSITION d", "COMPOSITION")]
    [InlineData("SELECT c[at0001]/name/value FROM EHR e CONTAINS COMPOSITION c", "predicate")]
    [InlineData("SELECT o/data[at0001 and name/value='x']/origin/value FROM EHR e CONTAINS OBSERVATION o", "predicate")]
    [InlineData("SELECT o/data[name/value='x']/origin/value FROM EHR e CONTAINS OBSERVATION o", "predicate")]
    [InlineData("SELECT o/data/events[at0006]/time/value FROM EHR e CONTAINS OBSERVATION o", "data")]
    [InlineData("SELECT o/data[at0001]/events/time/value FROM EHR e CONTAINS OBSERVATION o", "events")]
    [InlineData("SELECT c/context/start_time[at0001]/value FROM EHR e CONTAINS COMPOSITION c", "start_time")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = c/language/code_string", "path")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/context/start_time/value > '10:00:00'", "time")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/context/start_time/value > '2026-01-01T10:00:00'", "offset")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/context/start_time/value > '2026-01-01T10:00:00.12345678Z'", "precision")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/context/start_time/value > '2026-01-01T10:00:00.12345670001+01:00'", "precision")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value > true", "boolean")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = $missing", "missing")]
    [InlineData("SELECT c/name/value, COUNT(c/name/value) FROM EHR e CONTAINS COMPOSITION c", "aggregate")]
    [InlineData("SELECT 'k', c/name/value, COUNT(*) FROM EHR e CONTAINS COMPOSITION c", "aggregate")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = NULL", "NULL")]
    [InlineData("SELECT COUNT(c/name/value) FROM EHR e CONTAINS COMPOSITION c ORDER BY c/name/value", "ORDER BY")]
    [InlineData("SELECT DISTINCT c/name/value FROM EHR e CONTAINS COMPOSITION c ORDER BY c/uid/value", "ORDER BY")]
    [InlineData("SELECT MIN(c) FROM EHR e CONTAINS COMPOSITION c", "MIN")]
    public async Task GivenUnsupportedQuery_WhenExecuting_ThenNamedNotSupportedWithoutResolving(string aql, string named)
    {
        AqlExecutionResult result = await ExecuteAsync(aql);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain(named, Case.Insensitive);
        _resolverCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("SELECT TOP 1 c/name/value FROM COMPOSITION c", 0, null)]
    [InlineData("SELECT TOP 2 FORWARD c/name/value FROM COMPOSITION c", null, 2)]
    [InlineData("SELECT TOP 2 BACKWARD c/name/value FROM COMPOSITION c ORDER BY c/name/value", null, 5)]
    public async Task GivenTopWhoseWindowIsEmpty_WhenExecuting_ThenNoRowsWithoutResolving(string aql, int? fetch, int? offset)
    {
        AqlExecutionResult result = await ExecuteAsync(aql, fetch: fetch, offset: offset);

        AqlExecutionResult.Rows rows = result.ShouldBeOfType<AqlExecutionResult.Rows>();
        rows.Columns.ShouldBe([new AqlResultColumn("#0", "/name/value")]);
        rows.Values.ShouldBeEmpty();
        _resolverCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("SELECT TOP 11 c/name/value FROM COMPOSITION c", null)]
    [InlineData("SELECT TOP 11 FORWARD c/name/value FROM COMPOSITION c", null)]
    [InlineData("SELECT TOP 11 BACKWARD c/name/value FROM COMPOSITION c ORDER BY c/name/value", null)]
    [InlineData("SELECT TOP 12 c/name/value FROM COMPOSITION c", 1)]
    public async Task GivenTopAboveRowCap_WhenExecuting_ThenNotSupportedWithoutResolving(string aql, int? offset)
    {
        AqlExecutionResult result = await ExecuteAsync(aql, offset: offset, options: new SqlServerAqlOptions { MaxRows = 10 });

        var refused = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        refused.Reason.ShouldContain("10");
        refused.IsResultLimit.ShouldBeTrue();
        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenUnorderedTopBackward_WhenExecuting_ThenNotSupportedWithoutResolving()
    {
        AqlExecutionResult result = await ExecuteAsync("SELECT TOP 2 BACKWARD c/name/value FROM COMPOSITION c");

        AqlExecutionResult.NotSupported unsupported = result.ShouldBeOfType<AqlExecutionResult.NotSupported>();
        unsupported.Scope.ShouldBe(AqlNotSupportedScope.Query);
        unsupported.Reason.ShouldContain("BACKWARD");
        _resolverCalls.ShouldBe(0);
    }

    /// <summary>
    /// Paths are typed against the RM before they run. Where a step's type is a family of types (an abstract
    /// ITEM_STRUCTURE or DATA_VALUE) the attribute must exist on at least one concrete member, so a typo or a step
    /// that can never be traversed is a named refusal rather than a NULL column that looks like missing data.
    /// </summary>
    [Theory]
    [InlineData("SELECT " + Item + "/value/bogus FROM EHR e CONTAINS OBSERVATION o", "bogus")]
    [InlineData("SELECT o/name/bogus FROM EHR e CONTAINS OBSERVATION o", "bogus")]
    [InlineData("SELECT c/name/value/foo FROM EHR e CONTAINS COMPOSITION c", "foo")]
    [InlineData("SELECT o/data[at0001]/events[at0006]/data[at0003]/items/value/magnitude FROM EHR e CONTAINS OBSERVATION o", "items")]
    [InlineData("SELECT o/name/value FROM EHR e CONTAINS OBSERVATION o WHERE o/data[at0001]/events[at0006]/data[at0003]/items/value/magnitude > 1", "items")]
    [InlineData("SELECT o/name/value FROM EHR e CONTAINS OBSERVATION o WHERE o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/bogus = 1", "bogus")]
    [InlineData("SELECT " + Item + "/value[at0001]/magnitude FROM EHR e CONTAINS OBSERVATION o", "value")]
    [InlineData("SELECT o/data[at0001]/events/time/value FROM EHR e CONTAINS OBSERVATION o", "events")]
    public async Task GivenPathThatNoRmTypeCanTraverse_WhenExecuting_ThenNamedNotSupportedWithoutResolving(string aql, string named)
    {
        AqlExecutionResult result = await ExecuteAsync(aql);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain(named, Case.Insensitive);
        _resolverCalls.ShouldBe(0);
    }

    /// <summary>
    /// A bare object, such as a whole node, is never made distinct, ordered or aggregated, and a whole repeated attribute is
    /// not projected or counted either.
    /// </summary>
    [Theory]
    [InlineData("SELECT DISTINCT o FROM EHR e CONTAINS OBSERVATION o")]
    [InlineData("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o ORDER BY o")]
    [InlineData("SELECT DISTINCT " + Item + " FROM EHR e CONTAINS OBSERVATION o")]
    [InlineData("SELECT o/data[at0001]/events FROM EHR e CONTAINS OBSERVATION o")]
    [InlineData("SELECT COUNT(o/data[at0001]/events) FROM EHR e CONTAINS OBSERVATION o")]
    [InlineData("SELECT MAX(" + Item + ") FROM EHR e CONTAINS OBSERVATION o")]
    public async Task GivenAnUnsupportedBareObjectUse_WhenExecuting_ThenNamedNotSupportedWithoutResolving(string aql)
    {
        AqlExecutionResult result = await ExecuteAsync(aql);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("bare object", Case.Insensitive);
        _resolverCalls.ShouldBe(0);
    }

    /// <summary>
    /// The parser rejects a repeated variable itself, so these ASTs are built by hand: the compiler receives
    /// <see cref="AqlQuery"/> values and must not rely on how they were produced.
    /// </summary>
    public static TheoryData<string> DuplicateVariableCases => new()
    {
        "same name nested",
        "same name differing only by case",
        "composition reuses the EHR variable",
        "same name in both OR branches",
        "same name in AND branches",
    };

    [Theory]
    [MemberData(nameof(DuplicateVariableCases))]
    public async Task GivenVariableDeclaredTwice_WhenExecuting_ThenNotSupportedNamesTheDuplicateWithoutResolving(string scenario)
    {
        AqlPosition p = AqlPosition.None;
        AqlClassExpression Cls(string type, string variable, AqlContainment? contains = null) =>
            new(type, variable, null, null, contains, p);

        AqlClassExpression from = scenario switch
        {
            "same name nested" => Cls("EHR", "e", Cls("COMPOSITION", "c", Cls("OBSERVATION", "c"))),
            "same name differing only by case" => Cls("EHR", "e", Cls("COMPOSITION", "c", Cls("OBSERVATION", "C"))),
            "composition reuses the EHR variable" => Cls("EHR", "e", Cls("COMPOSITION", "E")),
            "same name in both OR branches" => Cls(
                "EHR",
                "e",
                Cls("COMPOSITION", "c", new AqlContainmentOr([Cls("OBSERVATION", "o"), Cls("OBSERVATION", "o")], p))),
            "same name in AND branches" => Cls(
                "EHR",
                "e",
                Cls("COMPOSITION", "c", new AqlContainmentAnd([Cls("OBSERVATION", "o"), Cls("EVALUATION", "o")], p))),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null),
        };
        AqlQuery parsed = AqlTestData.Parse("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c");
        var query = new AqlQuery(parsed.Select, from, null, [], null, null, p);

        AqlExecutionResult result = await ExecuteAsync(query);

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("more than once");
        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenNullOrUnsupportedParameterValue_WhenExecuting_ThenNotSupportedWithoutResolving()
    {
        const string Aql = "SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c WHERE c/name/value = $p";

        AqlExecutionResult nullValue = await ExecuteAsync(Aql, new Dictionary<string, object?> { ["p"] = null });
        AqlExecutionResult objectValue = await ExecuteAsync(Aql, new Dictionary<string, object?> { ["p"] = new object() });

        nullValue.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("$p");
        objectValue.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("$p");
        _resolverCalls.ShouldBe(0);
    }

    private Task<AqlExecutionResult> ExecuteAsync(
        string aql,
        IReadOnlyDictionary<string, object?>? parameters = null,
        TenantId? tenant = null,
        int? fetch = null,
        int? offset = null,
        SqlServerAqlOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(AqlTestData.Parse(aql), parameters, tenant, fetch, offset, options, cancellationToken);

    private Task<AqlExecutionResult> ExecuteAsync(
        AqlQuery query,
        IReadOnlyDictionary<string, object?>? parameters = null,
        TenantId? tenant = null,
        int? fetch = null,
        int? offset = null,
        SqlServerAqlOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var executor = new SqlServerAqlExecutor(
            _ =>
            {
                _resolverCalls++;
                return "Server=unused.invalid;Connect Timeout=1";
            },
            options);
        return executor.ExecuteAsync(
            tenant ?? Tenant,
            query,
            parameters ?? new Dictionary<string, object?>(),
            fetch,
            offset,
            cancellationToken);
    }

    private sealed class CancellingParameters(CancellationTokenSource source)
        : ReadOnlyDictionary<string, object?>(new Dictionary<string, object?> { ["first"] = "alpha", ["second"] = "beta" }),
          IReadOnlyDictionary<string, object?>
    {
        public List<string> Lookups { get; } = [];

        bool IReadOnlyDictionary<string, object?>.TryGetValue(string key, out object? value)
        {
            Lookups.Add(key);
            if (Lookups.Count == 1)
            {
                source.Cancel();
            }

            return TryGetValue(key, out value);
        }
    }
}
