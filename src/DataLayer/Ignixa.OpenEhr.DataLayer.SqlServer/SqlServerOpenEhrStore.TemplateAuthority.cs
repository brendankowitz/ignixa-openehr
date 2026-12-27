// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Data;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore
{
    private readonly SqlTemplateAuthority? _authority;
    private readonly Action? _pendingReleaseFailed;
    private readonly ConcurrentQueue<(TenantId Tenant, string Owner)> _pendingReleases = new();
    private int _reconciled;

    /// <summary>
    /// Creates a hosted store whose protection writes can only use the authority's session, with no purge key: it
    /// refuses every physical delete.
    /// </summary>
    public SqlServerOpenEhrStore(SqlTemplateAuthority authority, Action pendingReleaseFailed)
        : this(authority, pendingReleaseFailed, new HmacSourceKeyDigester(NoPurgeKeys.Instance), TimeProvider.System)
    {
    }

    /// <summary>Creates a hosted store whose protection writes can only use the authority's session.</summary>
    /// <param name="authority">The template authority, whose database holds every tenant's data.</param>
    /// <param name="pendingReleaseFailed">Called when releasing a pending protection fails.</param>
    /// <param name="sourceKeyDigester">Digests the sources a physical delete erases, and those a write is checked for.</param>
    /// <param name="timeProvider">Dates the tombstones.</param>
    public SqlServerOpenEhrStore(
        SqlTemplateAuthority authority, Action pendingReleaseFailed, ISourceKeyDigester sourceKeyDigester, TimeProvider timeProvider)
        : this(_ => authority.ConnectionString, sourceKeyDigester, timeProvider)
    {
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(pendingReleaseFailed);
        _authority = authority;
        _pendingReleaseFailed = pendingReleaseFailed;
    }

    /// <summary>Reconciles each served tenant before exposing the protection store to bootstrap or reload.</summary>
    /// <param name="servedTenants">Tenant IDs and whether each has FHIR integration configured.</param>
    /// <param name="cancellationToken">The host startup cancellation token.</param>
    public async Task ReconcileTemplateProtectionAsync(
        IReadOnlyDictionary<TenantId, bool> servedTenants, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(servedTenants);
        SqlTemplateAuthority authority = _authority ?? throw new InvalidOperationException("This is not a hosted SQL store.");
        if (Interlocked.CompareExchange(ref _reconciled, -1, 0) != 0)
        {
            throw new InvalidOperationException("SQL template protection has already been reconciled.");
        }

        try
        {
            byte[] prefix = EncodeProtectionOwner(authority.PendingOwnerPrefix);
            byte[] stable = EncodeProtectionOwner(authority.StableOwner);
            foreach ((TenantId tenant, bool enabled) in servedTenants)
            {
                await ReconcileTenantAsync(authority, tenant, prefix, stable, enabled, cancellationToken);
            }

            Volatile.Write(ref _reconciled, 1);
        }
        catch
        {
            Volatile.Write(ref _reconciled, 0);
            throw;
        }
    }

    private static async Task ReconcileTenantAsync(
        SqlTemplateAuthority authority, TenantId tenant, byte[] prefix, byte[] stable, bool enabled, CancellationToken cancellationToken)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(authority.RenewalInterval);
        await RunOnAuthorityAsync(
            authority,
            tenant,
            async (transaction, ct) =>
            {
                await using SqlCommand command = CreateCommand(
                    transaction,
                    tenant,
                    """
                    DELETE FROM dbo.TemplateProtection
                    WHERE TenantId = @tenantId AND (
                        (DATALENGTH(OwnerId) >= DATALENGTH(@prefix)
                            AND SUBSTRING(OwnerId, 1, DATALENGTH(@prefix)) = @prefix)
                        OR (@clearStable = 1 AND
                    """ + " " + OwnerMatchesSql + "));",
                    new SqlParameter("@prefix", SqlDbType.VarBinary, -1) { Value = prefix },
                    new SqlParameter("@clearStable", SqlDbType.Bit) { Value = !enabled },
                    OwnerParameter(stable));
                return await command.ExecuteNonQueryAsync(ct);
            },
            attempt.Token);
    }

    /// <summary>Retries at most one exact known-ended reservation; never scans the pending namespace.</summary>
    public async Task RetryPendingTemplateReleaseAsync(CancellationToken cancellationToken)
    {
        if (_pendingReleases.TryDequeue(out var pending))
        {
            try
            {
                await ReleaseKnownEndedAsync(pending.Tenant, pending.Owner, cancellationToken);
            }
            catch (Exception exception) when (IsPendingReleaseFailure(exception))
            {
                // ReleaseKnownEndedAsync already reported the fault and requeued it if still authoritative.
            }
        }
    }

    private bool IsHostedPendingRelease(string owner) =>
        _authority is { } authority
        && owner.StartsWith(authority.PendingOwnerPrefix, StringComparison.Ordinal)
        && Guid.TryParseExact(owner.AsSpan(authority.PendingOwnerPrefix.Length), "D", out _);

    internal static bool IsPendingReleaseFailure(Exception exception) =>
        exception is not ObjectDisposedException && SqlTemplateAuthority.IsOperationFailure(exception);

    private async Task ReleaseKnownEndedAsync(
        TenantId tenantId, string owner, CancellationToken cancellationToken)
    {
        // The lifecycle's empty pending-owner replacement is the reload's finally boundary, not a discovery sweep.
        try
        {
            await RunInTemplateProtectionTransactionAsync(
                tenantId,
                async (transaction, ct) =>
                {
                    await using SqlCommand command = CreateCommand(
                        transaction, tenantId, DeleteOwnerProtectionsSql, OwnerParameter(EncodeProtectionOwner(owner)));
                    return await command.ExecuteNonQueryAsync(ct);
                },
                cancellationToken);
        }
        catch (Exception exception) when (_authority!.PreviouslyHeld && IsPendingReleaseFailure(exception))
        {
            if (_authority.IsHeld)
            {
                _pendingReleases.Enqueue((tenantId, owner));
            }

            try
            {
                _pendingReleaseFailed!();
            }
            catch (Exception)
            {
                // A failed log sink must not mask the reload's result either.
            }

            throw;
        }
    }

    private static Task<T> RunOnAuthorityAsync<T>(
        SqlTemplateAuthority authority,
        TenantId tenantId,
        Func<SqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        return authority.RunAsync(
            async (connection, ct) =>
            {
                // Same transaction ordering as RunInWriteTransactionAsync, without opening or owning a connection.
                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                await TransactionSession.EnableXactAbortAsync(transaction, connection.CommandTimeout, ct);
                await AcquireLifecycleTenantLockAsync(transaction, tenantId, ct);

                await authority.RequireGenerationAsync(transaction, ct);
                T result = await work(transaction, ct);
                // A monitor that timed out waiting for the gate may already have fenced this incarnation.
                await authority.RequireGenerationAsync(transaction, ct);
                await transaction.CommitAsync(ct);
                return result;
            },
            cancellationToken);
    }

    private static async Task AcquireLifecycleTenantLockAsync(
        SqlTransaction transaction, TenantId tenantId, CancellationToken cancellationToken)
    {
        // Same lock as all tenant writers, but never wait behind one while holding the authority's renewal gate.
        await using SqlCommand command = CreateCommand(
            transaction,
            tenantId,
            """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = @lockResource, @LockMode = N'Exclusive',
                @LockOwner = N'Transaction', @LockTimeout = 0;
            SELECT @result;
            """,
            SqlTenantWriteLock.ResourceParameter(tenantId));
        int status = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        if (status is -1 or -3)
        {
            throw new TemplateLifecycleContentionException();
        }

        if (status < 0)
        {
            throw new InvalidOperationException("SQL template lifecycle could not verify the tenant write lock.");
        }
    }
}
