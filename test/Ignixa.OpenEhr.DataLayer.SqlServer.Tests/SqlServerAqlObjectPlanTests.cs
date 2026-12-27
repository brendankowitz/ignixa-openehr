// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Xunit.Abstractions;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Records the actual plans of whole-composition queries beside a scalar control, over 1,000 EHRs and 10,000 compositions.
/// It reports access paths, reads, grants and output, and measures no latency. Opt-in like the other benchmarks; run it by
/// name, because its category also selects the one-million-composition trial.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class SqlServerAqlObjectPlanTests(SqlServerTestDatabases databases, ITestOutputHelper output) : IClassFixture<SqlServerTestDatabases>
{
    private const int Ehrs = 1000;

    [SqlServerBenchmarkFact]
    public async Task GivenTenThousandCompositions_WhenSelectingThemWhole_ThenTheirPlansAreRecordedBesideAScalarControl()
    {
        CancellationToken cancellationToken = CancellationToken.None;
        var report = new AqlBenchmarkReport(Environment.GetEnvironmentVariable(AqlBenchmarkReport.OutputFileVariable));
        try
        {
            AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.CreateAsync(databases, report.Note, cancellationToken, ehrs: Ehrs);
            await SchemaDeployer.DeployAsync(dataset.Database, cancellationToken);
            AqlBenchmarkDataset.Counts counts = await dataset.CountAsync(cancellationToken);
            counts.ShouldBe(new AqlBenchmarkDataset.Counts(Ehrs, 10 * Ehrs, Ehrs, 110 * Ehrs));
            report.Note("server: " + await dataset.DescribeServerAsync(cancellationToken));
            report.Note("fixture: " + counts);

            // Every query fetches what the executor would by default: one row past MaxRows.
            var options = new SqlServerAqlOptions();
            long fetch = options.MaxRows + 1L;
            report.Note(FormattableString.Invariant($"fetch={fetch} for every query"));
            Guid ehrId = (await dataset.SampleEhrIdsAsync(Ehrs / 2, cancellationToken))[0];
            foreach ((string scope, string predicate, long rows) in new[] { ("scoped", "[ehr_id/value = $ehrId]", 10L), ("population", string.Empty, fetch) })
            {
                foreach ((string name, string projection, string order) in new[]
                {
                    ("object", "c", string.Empty),
                    ("object-ordered", "c", " ORDER BY c/name/value"),
                    ("scalar-control", "c/name/value", string.Empty),
                })
                {
                    string aql = $"SELECT {projection} FROM EHR e{predicate} CONTAINS COMPOSITION c{order}";
                    Dictionary<string, object?> parameters = predicate.Length == 0 ? [] : new() { ["ehrId"] = ehrId };
                    CompiledAqlQuery compiled = AqlSqlCompiler.Compile(
                        Parse(aql), parameters, AqlBenchmarkModel.TenantId, 0, fetch, options, cancellationToken);
                    IReadOnlyList<string> plan = await AqlBenchmarkPlan.DescribeAsync(
                        dataset.Database, compiled, scope + "-" + name, options.CommandTimeout, cancellationToken);
                    report.Note($"[{scope}-{name}] {aql}");
                    foreach (string line in plan)
                    {
                        report.Note(line);
                    }

                    plan.ShouldContain(line => line.Contains(FormattableString.Invariant($"; {rows} result rows;"), StringComparison.Ordinal), aql);
                }
            }
        }
        finally
        {
            await report.PublishAsync(output.WriteLine);
        }
    }
}
