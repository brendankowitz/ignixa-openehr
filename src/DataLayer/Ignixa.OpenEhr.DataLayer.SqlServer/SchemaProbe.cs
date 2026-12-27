// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// A single read-only look at the schema ledger <c>dbo.SchemaVersion</c>, for a host that never deploys the schema itself
/// (the default deployment mode: an operator or a pipeline applies the migrations out of band). It needs only
/// <c>SELECT</c> on that one object, so a runtime login limited to object-level grants can run it.
/// </summary>
public static class SchemaProbe
{
    private const string LedgerQuery =
        """
        SELECT COUNT(*),
               ISNULL(MAX([Version]), 0),
               ISNULL(MAX(CASE WHEN [Version] = @required THEN 1 ELSE 0 END), 0)
        FROM dbo.SchemaVersion;
        """;

    // The deadline bounds connection, login and query together, so a half-open server cannot hold the caller.
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Classifies the ledger of the database <paramref name="connectionString"/> names against
    /// <see cref="SchemaDeployer.LatestVersion"/>, the version the embedded migrations end at. The ledger is compatible
    /// when it records that version, whether or not it also records newer ones; a newer version without the required one
    /// is not accepted. Nothing is created or changed, and no server error text reaches the result: a failure to connect
    /// is <see cref="SchemaProbeStatus.Unavailable"/>, a missing table is <see cref="SchemaProbeStatus.LedgerMissing"/>,
    /// and a permission or shape failure is <see cref="SchemaProbeStatus.Unreadable"/>, never "missing". Object
    /// existence is deliberately not queried through <c>OBJECT_ID</c>: it returns NULL for an object the login cannot see,
    /// which would report an existing ledger as missing.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller's <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<SchemaProbeResult> ProbeAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        cancellationToken.ThrowIfCancellationRequested();

        int required = SchemaDeployer.LatestVersion;
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(Deadline);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(bounded.Token);
            await using var command = new SqlCommand(LedgerQuery, connection);
            command.Parameters.Add(new SqlParameter("@required", SqlDbType.Int) { Value = required });
            await using SqlDataReader reader = await command.ExecuteReaderAsync(bounded.Token);
            await reader.ReadAsync(bounded.Token);
            // ISNULL keeps every column non-NULL: an empty ledger is reported by its row count.
            int rows = reader.GetInt32(0);
            return Classify(required, rows, reader.GetInt32(1), hasRequired: reader.GetInt32(2) == 1);
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested
            && exception is OperationCanceledException or SqlException)
        {
            // SqlClient reports a canceled command as a SqlException; the caller's cancellation is not a finding.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Only the probe's own deadline: the caller's token is not canceled.
            return new SchemaProbeResult(SchemaProbeStatus.Unavailable, required, null);
        }
        catch (SqlException exception)
        {
            return new SchemaProbeResult(StatusOf(exception), required, null);
        }
        catch (InvalidCastException)
        {
            return new SchemaProbeResult(SchemaProbeStatus.Unreadable, required, null);
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException)
        {
            return new SchemaProbeResult(SchemaProbeStatus.Unavailable, required, null);
        }
    }

    private static SchemaProbeResult Classify(int required, int rows, int highest, bool hasRequired)
    {
        if (rows == 0)
        {
            return new SchemaProbeResult(SchemaProbeStatus.LedgerEmpty, required, null);
        }

        SchemaProbeStatus status = hasRequired ? SchemaProbeStatus.Compatible
            : highest > required ? SchemaProbeStatus.LedgerLacksRequiredVersion
            : SchemaProbeStatus.LedgerTooOld;
        return new SchemaProbeResult(status, required, highest);
    }

    private static SchemaProbeStatus StatusOf(SqlException exception) => exception.Number switch
    {
        208 => SchemaProbeStatus.LedgerMissing,

        // Permission denied (object, column, database principal) and a ledger that is not the deployer's: a missing or
        // renamed column, or values that are not integers.
        229 or 230 or 262 or 297 or 916 or 207 or 245 or 8114 or 8115 => SchemaProbeStatus.Unreadable,
        _ => SchemaProbeStatus.Unavailable,
    };
}
