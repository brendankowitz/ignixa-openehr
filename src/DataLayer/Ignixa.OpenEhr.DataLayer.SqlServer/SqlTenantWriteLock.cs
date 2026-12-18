// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using Ignixa.OpenEhr.Domain;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The tenant's exclusive write lock: a transaction-owned <c>sp_getapplock</c> on one resource per tenant. Every
/// writer of a tenant holds it, so tenant-wide checks made before a write still hold when the write happens, and
/// writers of different tenants never wait for each other on it.
/// </summary>
internal static class SqlTenantWriteLock
{
    private const string ResourcePrefix = "Ignixa.OpenEhr.Tenant.";

    /// <summary>The error number a writer raises when its transaction does not hold the lock exclusively.</summary>
    public const int NotHeldError = 50101;

    /// <summary>
    /// A statement that raises <see cref="NotHeldError"/> unless the current transaction holds the lock whose resource
    /// is bound as <c>@lockResource</c> (see <see cref="ResourceParameter"/>) exclusively. A writer whose correctness
    /// depends on the lock runs it before its first write.
    /// </summary>
    public static readonly string RequireHeldSql =
        $"""
        IF APPLOCK_MODE(N'public', @lockResource, N'Transaction') <> N'Exclusive'
            THROW {NotHeldError}, N'The transaction does not hold the tenant''s exclusive write lock.', 1;
        """;

    /// <summary>
    /// Takes <paramref name="tenantId"/>'s lock in <paramref name="transaction"/>, waiting as long as the command
    /// timeout and <paramref name="cancellationToken"/> allow. The lock is released when the transaction ends.
    /// </summary>
    /// <exception cref="InvalidOperationException"><c>sp_getapplock</c> did not grant the lock.</exception>
    public static Task AcquireAsync(SqlTransaction transaction, TenantId tenantId, CancellationToken cancellationToken) =>
        AcquireAsync(transaction, tenantId, transaction.Connection!.CommandTimeout, cancellationToken);

    /// <summary>
    /// Takes <paramref name="tenantId"/>'s lock in <paramref name="transaction"/>, waiting up to
    /// <paramref name="commandTimeout"/> seconds (0 waits indefinitely) and as long as
    /// <paramref name="cancellationToken"/> allows. The lock is released when the transaction ends.
    /// </summary>
    /// <exception cref="InvalidOperationException"><c>sp_getapplock</c> did not grant the lock.</exception>
    public static async Task AcquireAsync(SqlTransaction transaction, TenantId tenantId, int commandTimeout, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = @lockResource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = -1;
            SELECT @result;
            """,
            transaction.Connection,
            transaction)
        {
            CommandTimeout = commandTimeout,
        };
        command.Parameters.Add(ResourceParameter(tenantId));

        // 0 = granted, 1 = granted after waiting; negative values are timeout, cancel or deadlock.
        int status = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        if (status < 0)
        {
            throw new InvalidOperationException(
                $"Could not acquire the write lock of tenant {tenantId} (sp_getapplock returned {status}).");
        }
    }

    /// <summary>The lock's resource name for <paramref name="tenantId"/>, bound as <c>@lockResource</c>.</summary>
    public static SqlParameter ResourceParameter(TenantId tenantId) =>
        new("@lockResource", SqlDbType.NVarChar, 255) { Value = ResourcePrefix + tenantId.ToString() };
}
