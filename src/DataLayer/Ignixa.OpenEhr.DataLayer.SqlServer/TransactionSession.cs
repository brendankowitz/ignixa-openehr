// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

internal static class TransactionSession
{
    /// <summary>
    /// Turns <c>XACT_ABORT</c> on for the session of <paramref name="transaction"/>, so a run-time error rolls the whole
    /// transaction back.
    /// </summary>
    /// <remarks>
    /// This must be its own batch with no parameters. A parameterized command runs inside <c>sp_executesql</c>, and a
    /// <c>SET</c> there reverts when that scope ends, before the transaction's next command. The caller passes the
    /// timeout its other commands in the transaction use, so setting up the session is bounded like the work it guards.
    /// </remarks>
    public static async Task EnableXactAbortAsync(SqlTransaction transaction, int commandTimeout, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("SET XACT_ABORT ON;", transaction.Connection, transaction)
        {
            CommandTimeout = commandTimeout,
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
