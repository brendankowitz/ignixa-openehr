// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The compiled SQL of an AQL query and the plan SQL Server cached for it, for a series that missed its target: what it
/// scans or seeks and how many rows it expected. Diagnostic only; it never decides a verdict.
/// </summary>
/// <remarks>
/// The plan comes from the plan cache rather than SHOWPLAN_XML because the executor runs parameterised SQL through
/// sp_executesql, and SHOWPLAN returns nothing for that call. It is the compile-time plan the measured executions used,
/// with sampled parameter values, so it is available even when every execution timed out.
/// </remarks>
internal static class AqlBenchmarkPlan
{
    private const int MaxOperators = 60;
    private const int NeedleLength = 400;
    private static readonly XNamespace Plan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";

    /// <summary>The compiled SQL and an indented list of its cached plan operators, or why the plan is unavailable.</summary>
    public static async Task<IReadOnlyList<string>> DescribeAsync(string database, CompiledAqlQuery compiled, CancellationToken cancellationToken)
    {
        List<string> lines = ["  compiled SQL:", .. compiled.Sql.Split('\n').Select(line => "    " + line.TrimEnd('\r'))];
        try
        {
            lines.AddRange(await CachedPlanAsync(database, compiled.Sql[..Math.Min(NeedleLength, compiled.Sql.Length)], cancellationToken));
        }
        catch (SqlException ex)
        {
            lines.Add("  cached plan unavailable: " + ex.Message);
        }

        return lines;
    }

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
            return ["  cached plan unavailable: no plan found in the plan cache"];
        }

        XDocument document = XDocument.Parse(xml);
        var lines = new List<string>();
        XElement? statement = document.Descendants(Plan + "StmtSimple").FirstOrDefault();
        lines.Add("  cached plan (statement cost " + (statement?.Attribute("StatementSubTreeCost")?.Value ?? "?") + "):");
        foreach (XElement op in document.Descendants(Plan + "RelOp").Take(MaxOperators))
        {
            int depth = op.Ancestors(Plan + "RelOp").Count();
            string objects = string.Join(
                ", ",
                op.Descendants(Plan + "Object")
                    .Where(o => o.Ancestors(Plan + "RelOp").First() == op)
                    .Select(o => $"{o.Attribute("Table")?.Value}.{o.Attribute("Index")?.Value}"));
            lines.Add(FormattableString.Invariant(
                $"    {new string(' ', depth * 2)}{op.Attribute("PhysicalOp")?.Value} ({op.Attribute("LogicalOp")?.Value}) estRows={op.Attribute("EstimateRows")?.Value} {objects}").TrimEnd());
        }

        return lines;
    }
}
