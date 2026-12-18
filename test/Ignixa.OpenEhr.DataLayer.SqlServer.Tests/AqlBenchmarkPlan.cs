// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The compiled SQL of an AQL query and the plan SQL Server ran for it, taken outside every timing: which operators read
/// the Node table, by which seek keys, and how many rows they actually read. Diagnostic only; it never decides a verdict.
/// </summary>
/// <remarks>
/// The actual plan comes from one extra execution with <c>SET STATISTICS XML ON</c>, the same compiled SQL and freshly bound
/// parameters, read through a reader exactly as the executor reads it. SHOWPLAN_XML is not used: the executor runs
/// parameterised SQL through sp_executesql, and SHOWPLAN returns nothing for that call. When the actual execution times out
/// or returns no plan, the plan cache's estimated plan stands in, and the report labels it as compile-time estimates that
/// say nothing about runtime.
/// </remarks>
internal static class AqlBenchmarkPlan
{
    private const int MaxOperators = 80;
    private const int NeedleLength = 400;
    private const string ShowplanColumn = "Microsoft SQL Server 2005 XML Showplan";
    private const string NodeTable = "[Node]";
    private static readonly XNamespace Plan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";

    /// <summary>The compiled SQL, then its actual plan or, failing that, its estimated plan, as report lines.</summary>
    public static async Task<IReadOnlyList<string>> DescribeAsync(
        string database, Func<CompiledAqlQuery> compile, TimeSpan commandTimeout, CancellationToken cancellationToken)
    {
        CompiledAqlQuery forText = compile();
        List<string> lines = ["  compiled SQL:", .. forText.Sql.Split('\n').Select(line => "    " + line.TrimEnd('\r'))];
        try
        {
            IReadOnlyList<string>? actual = await ActualPlanAsync(database, compile(), commandTimeout, cancellationToken);
            if (actual is not null)
            {
                lines.AddRange(actual);
                return lines;
            }

            lines.Add("  ACTUAL plan unavailable: the execution returned no showplan result");
        }
        catch (SqlException ex)
        {
            lines.Add(ex.Number == -2
                ? FormattableString.Invariant($"  ACTUAL plan unavailable: the plan execution hit the {commandTimeout.TotalSeconds:F0} s command timeout")
                : "  ACTUAL plan unavailable: " + ex.Message);
        }

        try
        {
            lines.AddRange(await CachedPlanAsync(database, forText.Sql[..Math.Min(NeedleLength, forText.Sql.Length)], cancellationToken));
        }
        catch (SqlException ex)
        {
            lines.Add("  estimated plan unavailable: " + ex.Message);
        }

        return lines;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; the compiled SQL has every value bound as a parameter, exactly as the executor runs it.")]
    private static async Task<IReadOnlyList<string>?> ActualPlanAsync(string database, CompiledAqlQuery compiled, TimeSpan commandTimeout, CancellationToken cancellationToken)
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
        string? planXml = null;
        long resultRows = 0;
        await using (SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            do
            {
                bool isPlan = reader.FieldCount == 1 && reader.GetName(0) == ShowplanColumn;
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (isPlan)
                    {
                        planXml = await reader.GetFieldValueAsync<string>(0, cancellationToken);
                    }
                    else
                    {
                        resultRows++;
                    }
                }
            }
            while (await reader.NextResultAsync(cancellationToken));
        }

        return planXml is null ? null : Summarize(XDocument.Parse(planXml), resultRows);
    }

    private static List<string> Summarize(XDocument document, long resultRows)
    {
        XElement? statement = document.Descendants(Plan + "StmtSimple").FirstOrDefault();
        var lines = new List<string>
        {
            FormattableString.Invariant($"  ACTUAL plan (SET STATISTICS XML ON, one execution outside the timing; {resultRows} result rows; statement cost {statement?.Attribute("StatementSubTreeCost")?.Value ?? "?"}):"),
        };

        var nodeOperators = new List<NodeOperator>();
        foreach (XElement op in document.Descendants(Plan + "RelOp"))
        {
            string[] tables = [.. OwnObjects(op).Select(o => o.Attribute("Table")?.Value ?? string.Empty)];
            string objects = string.Join(", ", OwnObjects(op).Select(o => $"{o.Attribute("Table")?.Value}.{o.Attribute("Index")?.Value}"));
            string[] seekColumns = [.. SeekColumns(op)];
            long actualRows = Counter(op, "ActualRows");
            long rowsRead = op.Descendants(Plan + "RunTimeCountersPerThread").Any(t => t.Attribute("ActualRowsRead") is not null)
                ? Counter(op, "ActualRowsRead")
                : actualRows;
            if (tables.Contains(NodeTable))
            {
                nodeOperators.Add(new NodeOperator(op.Attribute("PhysicalOp")?.Value ?? "?", seekColumns, rowsRead));
            }

            if (lines.Count <= MaxOperators)
            {
                int depth = op.Ancestors(Plan + "RelOp").Count();
                string seek = seekColumns.Length > 0 ? " seekKeys=[" + string.Join(", ", seekColumns) + "]" : string.Empty;
                lines.Add(FormattableString.Invariant(
                    $"    {new string(' ', depth * 2)}{op.Attribute("PhysicalOp")?.Value} estRows={op.Attribute("EstimateRows")?.Value} actualRows={actualRows} actualRowsRead={rowsRead} executions={Counter(op, "ActualExecutions")} {objects}{seek}").TrimEnd());
            }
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

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; constant SQL with the needle bound as a parameter.")]
    private static async Task<IEnumerable<string>> CachedPlanAsync(string database, string needle, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT TOP (1) CAST(qp.query_plan AS nvarchar(max))
            FROM sys.dm_exec_cached_plans AS cp
            CROSS APPLY sys.dm_exec_sql_text(cp.plan_handle) AS st
            CROSS APPLY sys.dm_exec_query_plan(cp.plan_handle) AS qp
            WHERE CHARINDEX(@needle, st.text) > 0 AND st.text NOT LIKE N'%dm_exec_cached_plans%' AND qp.query_plan IS NOT NULL
            ORDER BY cp.usecounts DESC;
            """;
        command.Parameters.Add(new SqlParameter("@needle", SqlDbType.NVarChar, -1) { Value = needle });
        if (await command.ExecuteScalarAsync(cancellationToken) is not string xml)
        {
            return ["  estimated plan unavailable: no plan found in the plan cache"];
        }

        XDocument document = XDocument.Parse(xml);
        var lines = new List<string>();
        XElement? statement = document.Descendants(Plan + "StmtSimple").FirstOrDefault();
        lines.Add("  ESTIMATED cached plan (compile-time estimates only, NOT runtime evidence; statement cost " + (statement?.Attribute("StatementSubTreeCost")?.Value ?? "?") + "):");
        foreach (XElement op in document.Descendants(Plan + "RelOp").Take(MaxOperators))
        {
            int depth = op.Ancestors(Plan + "RelOp").Count();
            string objects = string.Join(", ", OwnObjects(op).Select(o => $"{o.Attribute("Table")?.Value}.{o.Attribute("Index")?.Value}"));
            string[] seekColumns = [.. SeekColumns(op)];
            string seek = seekColumns.Length > 0 ? " seekKeys=[" + string.Join(", ", seekColumns) + "]" : string.Empty;
            lines.Add(FormattableString.Invariant(
                $"    {new string(' ', depth * 2)}{op.Attribute("PhysicalOp")?.Value} ({op.Attribute("LogicalOp")?.Value}) estRows={op.Attribute("EstimateRows")?.Value} {objects}{seek}").TrimEnd());
        }

        return lines;
    }

    private sealed record NodeOperator(string PhysicalOp, string[] SeekColumns, long RowsRead)
    {
        public bool IsScopedSeek =>
            SeekColumns.Contains("TenantId", StringComparer.OrdinalIgnoreCase) && SeekColumns.Contains("EhrId", StringComparer.OrdinalIgnoreCase);
    }
}
