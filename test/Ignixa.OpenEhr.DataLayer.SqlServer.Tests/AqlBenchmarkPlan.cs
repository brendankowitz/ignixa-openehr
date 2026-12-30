// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The compiled SQL of an AQL query and the plan SQL Server ran for it, taken outside every timing: which operators read
/// the Node table, by which seek keys, and how many rows they actually read.
/// </summary>
/// <remarks>
/// The actual plan comes from one extra execution with <c>SET STATISTICS XML ON</c>, the same compiled SQL and freshly bound
/// parameters, read through a reader exactly as the executor reads it. SHOWPLAN_XML is not used: the executor runs
/// parameterised SQL through sp_executesql. The additional execution is not proof of which branch a sample took:
/// for that we also check the last actual counters immediately after each indexed call, before another can replace them.
/// </remarks>
internal static class AqlBenchmarkPlan
{
    internal const string ShowplanColumn = "Microsoft SQL Server 2005 XML Showplan";
    private const string NodeTable = "[Node]";
    private const int DatabaseInTransition = 952;
    internal const int MaxLastPlanAttempts = 5;

    /// <summary>The text of one statement <c>s</c> of the batch <c>t.text</c>. An end offset of -1 stands for the end of the batch.</summary>
    internal const string StatementText = """
        SUBSTRING(t.text, s.statement_start_offset / 2 + 1,
            (CASE s.statement_end_offset WHEN -1 THEN DATALENGTH(t.text) ELSE s.statement_end_offset END - s.statement_start_offset) / 2 + 1)
        """;

    private static readonly TimeSpan LastPlanRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly XNamespace Plan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";

    public static async Task<string> VerifyIndexedAsync(string database, CompiledAqlQuery compiled, int execution)
    {
        compiled.JsonControl.ShouldNotBeNull();
        // A fresh database, one worker, one exact statement. Fail closed on eviction/recompile or stale evidence.
        // The text of a cached trigger is read from its own database, which another test may be dropping. So this database's
        // plans are set aside first, by an attribute that is read without opening it, in a statement of its own.
        const string Sql = $"""
            DECLARE @mine TABLE (sql_handle varbinary(64), plan_handle varbinary(64), statement_start_offset int, statement_end_offset int,
                execution_count bigint, last_execution_time datetime, last_logical_reads bigint, last_spills bigint);
            INSERT INTO @mine
            SELECT s.sql_handle, s.plan_handle, s.statement_start_offset, s.statement_end_offset, s.execution_count, s.last_execution_time, s.last_logical_reads, s.last_spills
            FROM sys.dm_exec_query_stats s
            CROSS APPLY sys.dm_exec_plan_attributes(s.plan_handle) a
            WHERE a.attribute = N'dbid' AND CONVERT(int, a.value) = DB_ID();

            SELECT s.execution_count, s.last_logical_reads, s.last_spills, CONVERT(nvarchar(max), p.query_plan),
                {StatementText}, s.last_execution_time
            FROM @mine s
            CROSS APPLY sys.dm_exec_sql_text(s.sql_handle) t
            CROSS APPLY sys.dm_exec_query_plan_stats(s.plan_handle) p
            WHERE RIGHT(t.text, LEN(@sql)) = @sql;
            """;
        // Only this read-only lookup is retried: the sampled executions and the assertions below must never be.
        (var rows, int retries) = await RetryDatabaseTransitionAsync(() => TestSql.QueryAsync(database, Sql,
            r => (Executions: r.GetInt64(0), Reads: r.GetInt64(1), Spills: r.GetInt64(2), Xml: r.GetString(3), Statement: r.GetString(4), Started: r.GetDateTime(5)),
            ("@sql", compiled.Sql)), LastPlanRetryDelay);
        // The batch has one row per statement that ran; the fallback's has the OPENJSON.
        if (rows.Any(r => r.Statement.Contains("OPENJSON", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("The indexed execution ran the JSON fallback.");
        }

        var last = rows.Single(r => r.Statement.Contains("dbo.NumericFact", StringComparison.Ordinal));
        // The count is compiled for each execution, so its row always says one. The lookup of the path before it is not, so its
        // row counts the executions, and a count that started no earlier than the last lookup is the last one's.
        var lookup = rows.Single(r => r.Statement.StartsWith("DECLARE @path", StringComparison.Ordinal));
        lookup.Executions.ShouldBe((long)execution);
        last.Executions.ShouldBe(1L);
        last.Started.ShouldBeGreaterThanOrEqualTo(lookup.Started);
        string proof = IndexedProof(XDocument.Parse(last.Xml));
        string transition = retries == 0 ? string.Empty : FormattableString.Invariant($" (last-plan read retried {retries}x after SQL error {DatabaseInTransition})");
        return FormattableString.Invariant($"  execution={execution} logical reads={last.Reads} spilled pages={last.Spills} {proof}{transition}");
    }

    /// <summary>
    /// Runs an idempotent read, retrying only SQL error 952 (database in transition) up to <see cref="MaxLastPlanAttempts"/>
    /// attempts in all, <paramref name="delay"/> apart. The final 952 and every other failure surface unchanged.
    /// </summary>
    /// <returns>The value and how many 952 errors preceded it.</returns>
    internal static async Task<(T Value, int Retries)> RetryDatabaseTransitionAsync<T>(Func<Task<T>> read, TimeSpan delay)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return (await read(), attempt - 1);
            }
            catch (SqlException error) when (error.Number == DatabaseInTransition && attempt < MaxLastPlanAttempts)
            {
                await Task.Delay(delay);
            }
        }
    }

    /// <summary>Whether any of a batch's actual plans ran OPENJSON, as the JSON fallback of a population count does.</summary>
    internal static bool RanOpenJson(IEnumerable<string> plans) =>
        Executions(Counters([.. plans.Select(XDocument.Parse)], IsOpenJson)) > 0;

    private static bool IsOpenJson(XElement o) => ((string?)o.Attribute("Table"))?.Contains("OPENJSON", StringComparison.OrdinalIgnoreCase) == true;

    private static XElement[] Counters(XDocument[] documents, Func<XElement, bool> matches) =>
    [
        .. documents.SelectMany(d => d.Descendants(Plan + "Object")).Where(matches).Select(o => o.Ancestors(Plan + "RelOp").First())
            .SelectMany(op => op.Elements(Plan + "RunTimeInformation").Elements(Plan + "RunTimeCountersPerThread")),
    ];

    private static long Executions(XElement[] counters) => counters.Sum(t => (long)t.Attribute("ActualExecutions")!);

    private static string IndexedProof(params XDocument[] documents)
    {
        // The fallback is a statement of its own, so when it did not run its operators have no counters or no plan at all.
        if (Executions(Counters(documents, o => (string?)o.Attribute("Table") == NodeTable)) != 0
            || Executions(Counters(documents, IsOpenJson)) != 0)
        {
            throw new InvalidOperationException("The indexed execution ran the JSON fallback.");
        }

        XElement[] facts = Counters(documents, o => (string?)o.Attribute("Alias") == "[f]" && (string?)o.Attribute("Table") == "[NumericFact]");
        Executions(facts).ShouldBeGreaterThan(0);
        XElement[] active = [.. facts.Where(t => (long)t.Attribute("ActualExecutions")! > 0)];
        string Cost(string key, bool maximum = false)
        {
            if (active.Any(t => t.Attribute(key) is null))
            {
                return "unavailable";
            }

            IEnumerable<long> values = active.Select(t => (long)t.Attribute(key)!);
            return (maximum ? values.Max() : values.Sum()).ToString(CultureInfo.InvariantCulture);
        }

        return FormattableString.Invariant($"JSON/OPENJSON executions=0; fact rows={Cost("ActualRows")} threads={active.Length} logical reads={Cost("ActualLogicalReads")} CPU ms={Cost("ActualCPUms")} max thread elapsed ms={Cost("ActualElapsedms", maximum: true)}");
    }

    public static async Task<IReadOnlyList<string>> DescribeAsync(
        string database, CompiledAqlQuery compiled, string name, TimeSpan commandTimeout, CancellationToken cancellationToken)
    {
        List<string> lines = ["  compiled SQL:", .. compiled.Sql.Split('\n').Select(line => "    " + line.TrimEnd('\r'))];
        lines.AddRange(await ActualPlanAsync(database, compiled, name, commandTimeout, cancellationToken));
        return lines;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; the compiled SQL has every value bound as a parameter, exactly as the executor runs it.")]
    private static async Task<IReadOnlyList<string>> ActualPlanAsync(string database, CompiledAqlQuery compiled, string name, TimeSpan commandTimeout, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await using (SqlCommand statistics = connection.CreateCommand())
        {
            statistics.CommandText = "SET STATISTICS XML ON;";
            await statistics.ExecuteNonQueryAsync(cancellationToken);
        }

        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = compiled.Sql;
        command.CommandTimeout = (int)Math.Ceiling(commandTimeout.TotalSeconds);
        command.Parameters.AddRange([.. compiled.Parameters]);
        List<string> plans = [];
        long resultRows = 0;
        long resultTextBytes = 0;
        await using (SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            do
            {
                bool isPlan = reader.FieldCount == 1 && reader.GetName(0) == ShowplanColumn;
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (isPlan)
                    {
                        plans.Add(await reader.GetFieldValueAsync<string>(0, cancellationToken));
                    }
                    else
                    {
                        resultRows++;
                        resultTextBytes += TextBytes(reader);
                    }
                }
            }
            while (await reader.NextResultAsync(cancellationToken));
        }

        // A batch gives one plan per statement that ran; the one that reads the facts is the one to describe.
        plans.ShouldNotBeEmpty();
        string planXml = plans.Find(p => p.Contains("[NumericFact]", StringComparison.Ordinal)) ?? plans[^1];
        if (Environment.GetEnvironmentVariable(AqlBenchmarkReport.OutputFileVariable) is { Length: > 0 } path)
        {
            await File.WriteAllTextAsync($"{path}.{name}.sqlplan", planXml, cancellationToken);
        }

        XDocument document = XDocument.Parse(planXml);
        List<string> lines = Summarize(document, resultRows, resultTextBytes);
        if (compiled.JsonControl is not null)
        {
            lines.Add("  " + IndexedProof([.. plans.Select(XDocument.Parse)]));
        }
        else
        {
            lines.Add("  OPENJSON executed: " + (RanOpenJson(plans) ? "yes" : "no"));
        }

        return lines;
    }

    private static List<string> Summarize(XDocument document, long resultRows, long resultTextBytes)
    {
        XElement? statement = document.Descendants(Plan + "StmtSimple").FirstOrDefault();
        var lines = new List<string>
        {
            FormattableString.Invariant($"  ACTUAL plan (SET STATISTICS XML ON, one execution outside the timing; {resultRows} result rows; statement cost {statement?.Attribute("StatementSubTreeCost")?.Value ?? "?"}):"),
        };

        long reads = document.Descendants(Plan + "RelOp").Sum(op => Counter(op, "ActualLogicalReads"));
        int spills = document.Descendants(Plan + "SpillToTempDb").Count();
        long lobReads = document.Descendants(Plan + "RelOp").Sum(op => Counter(op, "ActualLobLogicalReads"));
        lines.Add(FormattableString.Invariant($"  logical reads={reads}; LOB logical reads={lobReads}; spill warnings={spills}; result text={resultTextBytes:N0} UTF-8 bytes"));
        XElement? grant = document.Descendants(Plan + "MemoryGrantInfo").FirstOrDefault();
        string Grant(string attribute) => grant?.Attribute(attribute)?.Value is { } kilobytes ? kilobytes + " KB" : "none";
        lines.Add($"  memory grant={Grant("GrantedMemory")}; max used={Grant("MaxUsedMemory")}");
        var nodeOperators = new List<NodeOperator>();
        foreach (XElement op in document.Descendants(Plan + "RelOp"))
        {
            string[] tables = [.. OwnObjects(op).Select(o => o.Attribute("Table")?.Value ?? string.Empty)];
            string objects = string.Join(", ", OwnObjects(op).Select(o => $"{o.Attribute("Table")?.Value}.{o.Attribute("Index")?.Value}"));
            string[] seekColumns = [.. SeekColumns(op)];
            long actualRows = Counter(op, "ActualRows");
            long rowsRead = op.Elements(Plan + "RunTimeInformation").Elements(Plan + "RunTimeCountersPerThread").Any(t => t.Attribute("ActualRowsRead") is not null)
                ? Counter(op, "ActualRowsRead")
                : actualRows;
            if (tables.Contains(NodeTable))
            {
                nodeOperators.Add(new NodeOperator(op.Attribute("PhysicalOp")?.Value ?? "?", seekColumns, rowsRead));
            }

            int depth = op.Ancestors(Plan + "RelOp").Count();
            string seek = seekColumns.Length > 0 ? " seekKeys=[" + string.Join(", ", seekColumns) + "]" : string.Empty;
            lines.Add(FormattableString.Invariant(
                $"    {new string(' ', depth * 2)}{op.Attribute("PhysicalOp")?.Value} estRows={op.Attribute("EstimateRows")?.Value} actualRows={actualRows} actualRowsRead={rowsRead} executions={Counter(op, "ActualExecutions")} {objects}{seek}").TrimEnd());
        }

        long nodeRowsRead = nodeOperators.Sum(n => n.RowsRead);
        bool scoped = nodeOperators.Count > 0 && nodeOperators.All(n => n.IsScopedSeek);
        lines.Add(FormattableString.Invariant($"  Node operators: {nodeOperators.Count}; Node rows actually read: {nodeRowsRead:N0}"));
        foreach (NodeOperator node in nodeOperators)
        {
            lines.Add(FormattableString.Invariant($"    {node.PhysicalOp}: {(node.IsScopedSeek ? "seek on TenantId and EhrId" : "NOT scoped (scan, or a seek without TenantId and EhrId)")} keys=[{string.Join(", ", node.SeekColumns)}] rowsRead={node.RowsRead:N0}"));
        }

        lines.Add("  VERIFY every Node access is a seek keyed on TenantId and EhrId: " + (scoped ? "YES" : nodeOperators.Count == 0 ? "NO (no Node operator in the plan)" : "NO"));
        return lines;
    }

    /// <summary>The size of the current row's text columns as UTF-8, which is how the result budget counts an object.</summary>
    private static long TextBytes(SqlDataReader reader)
    {
        long bytes = 0;
        for (int column = 0; column < reader.FieldCount; column++)
        {
            if (reader.GetValue(column) is string text)
            {
                bytes += Encoding.UTF8.GetByteCount(text);
            }
        }

        return bytes;
    }

    /// <summary>Objects read by this operator itself, not by the operators beneath it.</summary>
    private static IEnumerable<XElement> OwnObjects(XElement op) =>
        op.Descendants(Plan + "Object").Where(o => o.Ancestors(Plan + "RelOp").First() == op);

    /// <summary>The index columns this leaf operator seeks on; empty for a scan.</summary>
    private static IEnumerable<string> SeekColumns(XElement op) =>
        (op.Element(Plan + "IndexScan")?.Descendants(Plan + "SeekKeys").Descendants(Plan + "ColumnReference") ?? [])
            .Select(c => c.Attribute("Column")?.Value ?? string.Empty)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The sum of a runtime counter over every thread of the operator, which already totals its executions.</summary>
    private static long Counter(XElement op, string attribute) =>
        op.Element(Plan + "RunTimeInformation")?.Elements(Plan + "RunTimeCountersPerThread")
            .Sum(t => long.TryParse(t.Attribute(attribute)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : 0) ?? 0;

    private sealed record NodeOperator(string PhysicalOp, string[] SeekColumns, long RowsRead)
    {
        public bool IsScopedSeek =>
            SeekColumns.Contains("TenantId", StringComparer.OrdinalIgnoreCase) && SeekColumns.Contains("EhrId", StringComparer.OrdinalIgnoreCase);
    }
}
