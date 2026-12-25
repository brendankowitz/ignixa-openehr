// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The compiled statement wires the fixed typed refusals into every chronological use of a stored DV_DATE_TIME. This
/// inspects the generated SQL only; nothing here connects to a database, so it guards the wiring, not the SQL
/// semantics, which <see cref="SqlServerAqlExecutorTemporalOrderingTests"/> pins against SQL Server.
/// </summary>
public sealed class AqlSqlCompilerInstantRefusalTests
{
    private const string EventTime = "o/" + EventPath + "/time/value";
    private const string FromBp = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "]";

    [Theory]
    [InlineData("SELECT " + EventTime + FromBp + " WHERE " + EventTime + " >= '2026-01-01T00:00:00Z'")]
    [InlineData("SELECT " + EventTime + FromBp + " ORDER BY " + EventTime)]
    [InlineData("SELECT MIN(" + EventTime + ")" + FromBp)]
    public void GivenAChronologicalUseOfADateTime_WhenCompiling_ThenEveryUnconvertibleOffsetBearingValueRaisesAFixedRefusal(string statement)
    {
        string sql = AqlSqlCompiler.Compile(Parse(statement), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100).Sql;

        sql.ShouldContain("AQL_UNSUPPORTED:instant_precision:");
        sql.ShouldContain("AQL_UNSUPPORTED:instant_range:");
        // The ordinary conversion and the leap-second basis refuse instead of yielding NULL; only a missing seconds field stays NULL.
        CountOf(sql, "AQL_UNSUPPORTED:instant_invalid:").ShouldBeGreaterThanOrEqualTo(2);
        sql.ShouldContain("T[0-9][0-9]:[0-9][0-9][-+Z]%' THEN NULL ELSE CONVERT(datetimeoffset(7), CONVERT(nvarchar(max), CONVERT(int, N'AQL_UNSUPPORTED:instant_invalid:'");
        sql.ShouldContain("TRY_CONVERT(datetimeoffset(7), STUFF(");
        sql.ShouldContain(" IS NULL THEN CONVERT(datetimeoffset(7), CONVERT(nvarchar(max), CONVERT(int, N'AQL_UNSUPPORTED:instant_invalid:'");
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
