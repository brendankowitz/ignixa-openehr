// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Differential tests: Ignixa's <see cref="SqlServerAqlExecutor"/> against the result sets EHRbase 2.39.0 returned for the
/// vendored AQL corpus (<c>vendor/ehrbase-oracle</c>), over the same seed data. Every capture has an explicit decision in
/// <see cref="OracleCases"/>: compare the rows, pin a known difference, pin an unsupported refusal, or acknowledge that
/// EHRbase itself refused the query. The oracle is evidence of EHRbase's behaviour, not a specification; a difference is
/// decided by the specification or by Ignixa's documented design, never by loosening the comparison.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class SqlServerAqlOracleTests(OracleSeededDatabase seeded) : IClassFixture<OracleSeededDatabase>
{
    private static readonly IReadOnlyDictionary<string, OracleCapture> Captures =
        OracleCorpus.LoadCaptures().ToDictionary(c => c.Id, StringComparer.Ordinal);

    /// <summary>Gets the case ids, for the theory.</summary>
    public static TheoryData<string> CaseIds => OracleCases.Ids;

    [Fact]
    public void GivenTheVendoredCorpus_WhenCasesAreDecided_ThenEveryCaptureHasExactlyOneDecision()
    {
        // Order() keeps duplicates, so this also fails for a capture decided twice.
        OracleCases.All.Select(c => c.Id).Order(StringComparer.Ordinal).ShouldBe(Captures.Keys.Order(StringComparer.Ordinal));

        foreach (OracleCase decision in OracleCases.All)
        {
            // A refused capture is an error probe: it must not be compared, and a result capture must not be waved through as one.
            (decision.Disposition == OracleDisposition.OracleRefused).ShouldBe(Captures[decision.Id].IsRefused, decision.Id);

            if (decision.ErrorFragment is not null)
            {
                Captures[decision.Id].ErrorMessage.ShouldContain(decision.ErrorFragment, Case.Sensitive, decision.Id);
            }
        }
    }

    [Fact]
    public void GivenCasesThatRunTheCapturesOwnQuery_WhenCompiling_ThenIgnixaAcceptsTheQueryWithoutASqlServer()
    {
        // No SQL: compiling proves only that the query is inside the supported subset, not that its rows match.
        foreach (OracleCase decision in OracleCases.All.Where(c => c.Disposition is OracleDisposition.Compare or OracleDisposition.KnownDifference))
        {
            OracleCapture capture = Captures[decision.Id];
            string aql = decision.IgnixaAql ?? capture.Query;
            if (decision.IgnixaAql is not null)
            {
                CompileWithoutSql(capture.Query, capture).ShouldBeFalse($"{decision.Id}: the capture's own query is now supported, so the derivation is stale.");
            }

            CompileWithoutSql(aql, capture).ShouldBeTrue($"{decision.Id}: Ignixa does not compile the case's query.");
        }
    }

    [SqlServerTheory]
    [MemberData(nameof(CaseIds))]
    public async Task GivenAnOracleCapture_WhenIgnixaRunsTheCase_ThenItMeetsTheCaseDecision(string id)
    {
        OracleCase decision = OracleCases.Get(id);
        OracleCapture capture = Captures[id];

        if (decision.Disposition == OracleDisposition.OracleRefused)
        {
            capture.IsRefused.ShouldBeTrue(id);
            return;
        }

        OracleSeededDatabase.Seeded database = await seeded.GetAsync();
        switch (decision.Disposition)
        {
            case OracleDisposition.Compare:
                await AssertRowsMatchAsync(decision, capture, database);
                break;
            case OracleDisposition.KnownDifference:
                await AssertKnownDifferenceAsync(decision, capture, database);
                break;
            case OracleDisposition.IgnixaNotSupported:
                await AssertNotSupportedAsync(decision, capture, database);
                break;
            default:
                throw new InvalidOperationException($"{id}: unhandled disposition {decision.Disposition}.");
        }
    }

    private static async Task AssertRowsMatchAsync(OracleCase decision, OracleCapture capture, OracleSeededDatabase.Seeded database)
    {
        if (decision.IgnixaAql is not null)
        {
            // A derived case stands in for a query Ignixa cannot run; prove that is still true.
            (await RunAsync(database, capture.Query, capture)).ShouldBeOfType<AqlExecutionResult.NotSupported>(decision.Id);
        }

        AqlExecutionResult.Rows actual = RowsOrFail(decision, await RunAsync(database, decision.IgnixaAql ?? capture.Query, capture));

        IReadOnlyList<int> columns = decision.CaptureColumns ?? [.. Enumerable.Range(0, capture.ColumnNames.Count)];
        actual.Columns.Count.ShouldBe(columns.Count, $"{decision.Id}: column count");
        if (decision.ColumnNames is not null)
        {
            actual.Columns.Select(c => c.Name).ShouldBe(decision.ColumnNames, $"{decision.Id}: column names");
        }

        string? difference = OracleRows.Diff(
            ExpectedRows(capture, columns, database.Identities), actual.Values, capture.Ordered, decision.OrderKeyColumns, decision.InstantColumns);
        difference.ShouldBeNull($"{decision.Id}: {difference}");
    }

    private static async Task AssertKnownDifferenceAsync(OracleCase decision, OracleCapture capture, OracleSeededDatabase.Seeded database)
    {
        AqlExecutionResult.Rows actual = RowsOrFail(decision, await RunAsync(database, capture.Query, capture));

        IReadOnlyList<int> columns = [.. Enumerable.Range(0, capture.ColumnNames.Count)];
        List<IReadOnlyList<object?>> oracle = ExpectedRows(capture, columns, database.Identities);
        List<IReadOnlyList<object?>> pinned = decision.ExpectedIgnixaRowsJson is { } json
            ? ParseRows(json)
            : [.. oracle.Select(row => WithOmittedTypes(row, decision))];
        string? driftFromPinned = OracleRows.Diff(pinned, actual.Values, capture.Ordered, null, null);
        driftFromPinned.ShouldBeNull($"{decision.Id}: Ignixa no longer returns the pinned rows. {driftFromPinned}");

        // If EHRbase and Ignixa now agree, the entry is stale and the case belongs among the plain comparisons.
        OracleRows.Diff(oracle, actual.Values, capture.Ordered, null, null)
            .ShouldNotBeNull($"{decision.Id}: the oracle now agrees with Ignixa, so this is no longer a known difference.");
    }

    // Adding a member that the capture already has, or to an object it does not have, throws: the pin is then stale.
    private static IReadOnlyList<object?> WithOmittedTypes(IReadOnlyList<object?> row, OracleCase decision)
    {
        JsonNode root = JsonNode.Parse(row[0].ShouldBeOfType<JsonElement>(decision.Id).GetRawText())!;
        foreach ((string path, string type) in decision.OmittedTypes)
        {
            JsonNode owner = path.Split('/').Aggregate(
                root, (node, step) => int.TryParse(step, out int index) ? node[index]! : node[step].ShouldNotBeNull($"{decision.Id}: {path}"));
            owner.AsObject().Add("_type", type);
        }

        using JsonDocument document = JsonDocument.Parse(root.ToJsonString());
        return [document.RootElement.Clone(), .. row.Skip(1)];
    }

    private static async Task AssertNotSupportedAsync(OracleCase decision, OracleCapture capture, OracleSeededDatabase.Seeded database)
    {
        AqlExecutionResult result = await RunAsync(database, capture.Query, capture);
        string reason = result.ShouldBeOfType<AqlExecutionResult.NotSupported>(decision.Id).Reason;
        decision.UnsupportedFragments.Any(f => reason.Contains(f, StringComparison.Ordinal))
            .ShouldBeTrue($"{decision.Id}: the reason did not contain any of [{string.Join(" | ", decision.UnsupportedFragments)}]: {reason}");
    }

    private static bool CompileWithoutSql(string aql, OracleCapture capture)
    {
        // The compiler reads no identifiers, so any GUID stands in for a placeholder the seed would expand.
        string standIn = Guid.Empty.ToString();
        AqlParseResult parsed = AqlParser.Parse(PlaceholderPattern().Replace(aql, standIn));
        if (parsed.Query is null)
        {
            return false;
        }

        Dictionary<string, object?> parameters = capture.Parameters.ToDictionary(
            p => p.Key, p => ParameterValue(PlaceholderPattern().Replace(p.Value.GetRawText(), standIn)), StringComparer.Ordinal);
        try
        {
            AqlSqlCompiler.Compile(parsed.Query, parameters, tenantId: 1, skip: 0, take: 1000);
            return true;
        }
        catch (AqlNotSupportedException)
        {
            return false;
        }
    }

    private static object? ParameterValue(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return OracleRows.FromJson(document.RootElement);
    }

    [GeneratedRegex(@"\{\{[^{}]+\}\}")]
    private static partial Regex PlaceholderPattern();

    private static Task<AqlExecutionResult> RunAsync(OracleSeededDatabase.Seeded database, string aql, OracleCapture capture)
    {
        AqlParseResult parsed = AqlParser.Parse(database.Identities.Expand(aql));
        if (parsed.Query is null)
        {
            // The parser refuses what AQL itself defines but Ignixa does not support; that is a refusal like the compiler's.
            return Task.FromResult<AqlExecutionResult>(new AqlExecutionResult.NotSupported("Parser: " + string.Join("; ", parsed.Issues)));
        }

        Dictionary<string, object?> parameters = capture.Parameters.ToDictionary(
            p => p.Key, p => OracleRows.FromJson(database.Identities.Expand(p.Value)), StringComparer.Ordinal);
        return new SqlServerAqlExecutor(_ => database.Database).ExecuteAsync(
            OracleSeededDatabase.Tenant, parsed.Query, parameters, null, null, CancellationToken.None);
    }

    private static AqlExecutionResult.Rows RowsOrFail(OracleCase decision, AqlExecutionResult result) =>
        result as AqlExecutionResult.Rows ?? throw new Xunit.Sdk.XunitException($"{decision.Id}: Ignixa did not return rows: {result}");

    private static List<IReadOnlyList<object?>> ExpectedRows(OracleCapture capture, IReadOnlyList<int> columns, OracleIdentities identities) =>
        [.. capture.Rows.Select(row => (IReadOnlyList<object?>)[.. columns.Select(c => OracleRows.FromJson(identities.Expand(row[c])))])];

    private static List<IReadOnlyList<object?>> ParseRows(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(row => (IReadOnlyList<object?>)[.. row.EnumerateArray().Select(OracleRows.FromJson)])];
    }
}
