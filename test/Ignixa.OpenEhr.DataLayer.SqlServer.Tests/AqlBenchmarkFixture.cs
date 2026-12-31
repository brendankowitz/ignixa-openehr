// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Refuses a persistent database that an earlier benchmark changed, or that never held the whole 1M fixture.</summary>
internal static class AqlBenchmarkFixture
{
    private const string Restore = " Restore the loaded benchmark database first.";

    /// <summary>
    /// Checks the row counts, and that no candidate's setup ran here, which row counts cannot show. The counts come from
    /// metadata, so the check leaves the buffer pool as it was.
    /// </summary>
    public static async Task RequireRowsAsync(string database)
    {
        if (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM sys.tables WHERE object_id = OBJECT_ID(N'dbo.BenchmarkSetup');") != 0)
        {
            throw new InvalidOperationException("A candidate's setup changed this database." + Restore);
        }

        (string Table, long Rows)[] rows = [.. await TestSql.QueryAsync(database, """
            SELECT OBJECT_NAME(object_id), SUM(row_count) FROM sys.dm_db_partition_stats
            WHERE index_id IN (0, 1) AND object_id IN (OBJECT_ID(N'dbo.Ehr'), OBJECT_ID(N'dbo.Node'), OBJECT_ID(N'dbo.ObjectVersion'))
            GROUP BY object_id ORDER BY OBJECT_NAME(object_id);
            """, r => (r.GetString(0), r.GetInt64(1)))];
        if (!rows.SequenceEqual([("Ehr", 100_000L), ("Node", 11_000_000L), ("ObjectVersion", 1_100_000L)]))
        {
            throw new InvalidOperationException("The database does not hold the untouched 1M fixture. Found: " + string.Join(", ", rows) + "." + Restore);
        }
    }

    /// <summary>One untrusted live composition makes every population count read JSON, with the same answer.</summary>
    public static async Task RequireTrustedAsync(string database)
    {
        int untrusted = await TestSql.ScalarAsync<int>(database, """
            SELECT COUNT(*) FROM dbo.ObjectVersion v
            JOIN dbo.VersionedObject o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
            WHERE v.TenantId = @tenantId AND o.Kind = 1 AND v.IsLatest = 1 AND v.DataJson IS NOT NULL AND v.NumericFactsTrusted = 0;
            """, ("@tenantId", AqlBenchmarkModel.TenantId));
        if (untrusted != 0)
        {
            throw new InvalidOperationException(FormattableString.Invariant($"{untrusted} live compositions have untrusted facts, so counts would read JSON.") + Restore);
        }
    }

    /// <summary>Records, before a setup runs, that the database is no longer the plain fixture, even if the setup then fails.</summary>
    public static Task MarkSetupAsync(string database) =>
        TestSql.ExecuteAsync(database, "IF OBJECT_ID(N'dbo.BenchmarkSetup') IS NULL CREATE TABLE dbo.BenchmarkSetup (Id int);");
}
