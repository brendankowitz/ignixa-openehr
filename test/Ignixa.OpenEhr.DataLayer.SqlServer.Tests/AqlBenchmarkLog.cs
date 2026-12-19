// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Sampled lower bounds only. A short deployment can finish between samples.</summary>
internal sealed class AqlBenchmarkLog(Action<string> log)
{
    private long? _allocated;
    private long? _used;
    private long? _transaction;
    private int _failures;

    public string Summary => FormattableString.Invariant(
        $"sampled log bytes: peak allocated={Format(_allocated)} peak used={Format(_used)} peak transaction used+reserved={Format(_transaction)} failed probes={_failures}");

    private static string Format(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "unobserved";

    public void Record(long allocated, long total, long used, long transaction, long transactionUsed, long reserved)
    {
        _allocated = Math.Max(_allocated ?? 0, allocated);
        _used = Math.Max(_used ?? 0, used);
        if (transaction != 0)
        {
            _transaction = Math.Max(_transaction ?? 0, transactionUsed + reserved);
        }

        log(FormattableString.Invariant($"log sample {DateTime.UtcNow:O} bytes: allocated={allocated} DMV total={total} used={used} transaction={transaction} used={transactionUsed} reserved={reserved}"));
    }

    public async Task ObserveAsync(string database, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stop);
                await SampleAsync(database);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Deployment finished. Do not cancel a probe already reading its result.
        }
    }

    public async Task SampleAsync(string database)
    {
        try
        {
            // The isolated database has one writer. Exclude this probe and SQL Server's own transactions.
            await using var connection = new SqlConnection(database);
            await connection.OpenAsync();
            await using var command = new SqlCommand("""
                SET LOCK_TIMEOUT 2000;
                SELECT (SELECT SUM(CONVERT(bigint, size)) * 8192 FROM sys.database_files WHERE type = 1),
                    u.total_log_size_in_bytes, u.used_log_space_in_bytes,
                    ISNULL(t.transaction_id, 0), ISNULL(t.database_transaction_log_bytes_used, 0),
                    ISNULL(t.database_transaction_log_bytes_reserved, 0)
                FROM sys.dm_db_log_space_usage u
                OUTER APPLY (
                    SELECT TOP (1) d.transaction_id, d.database_transaction_log_bytes_used, d.database_transaction_log_bytes_reserved
                    FROM sys.dm_tran_database_transactions d
                    JOIN sys.dm_tran_session_transactions s ON s.transaction_id = d.transaction_id
                    WHERE d.database_id = DB_ID() AND d.database_transaction_type = 1
                        AND s.is_user_transaction = 1 AND s.session_id <> @@SPID
                    ORDER BY d.database_transaction_log_bytes_used DESC
                ) t;
                """, connection) { CommandTimeout = 4 };
            await using SqlDataReader reader = await command.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                Record(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5));
            }
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or InvalidCastException)
        {
            _failures++;
            string reason = ex is SqlException sql ? $"SQL {sql.Number}" : ex.GetType().Name;
            log(FormattableString.Invariant($"log sample {DateTime.UtcNow:O} unavailable ({reason})"));
        }
    }
}
