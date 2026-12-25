// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlTemplateAuthority
{
    private const string OwnerMatches = "LeaseId = 1 AND OwnerId = @owner AND Generation = @generation";
    private readonly Guid _owner = Guid.NewGuid();
    private readonly int _ordinaryWriterCommandTimeout;
    private readonly SqlTemplateLeaseOptions _lease;

    /// <summary>Renews the durable lease on the original verified session, or permanently fences this holder.</summary>
    public async Task RenewAsync(CancellationToken cancellationToken)
    {
        TimeSpan remaining = RemainingLease();
        if (remaining <= TimeSpan.Zero)
        {
            return;
        }

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(remaining);
        bool entered = false;
        bool probing = false;
        try
        {
            await _gate.WaitAsync(attempt.Token);
            entered = true;
            if (!IsHeld)
            {
                return;
            }

            // Once issued, await a definite renew outcome within the old lease window even if normal shutdown starts.
            // Shutdown already closed admission; canceling an in-flight renewal would make an early release ambiguous.
            TimeSpan window = RemainingLease();
            if (window <= TimeSpan.Zero)
            {
                return;
            }

            probing = true;
            using var renewal = new CancellationTokenSource(window);
            if (!await OwnsSessionLockAsync(_session!, renewal.Token))
            {
                MarkLost();
                return;
            }

            long started = Stopwatch.GetTimestamp();
            await using SqlCommand command = LeaseCommand(
                _session!,
                """
                DECLARE @now datetime2(7) = SYSUTCDATETIME();
                DECLARE @expires datetime2(7) = DATEADD(second, @lifetime, @now);
                UPDATE dbo.TemplateAuthorityLease
                SET LeaseExpiresUtc = @expires, TakeoverNotBeforeUtc = DATEADD(second, @work, DATEADD(second, @lifetime, @expires))
                OUTPUT inserted.Generation
                WHERE
                """ + " " + OwnerMatches + " AND LeaseExpiresUtc > @now;");
            if (await command.ExecuteScalarAsync(renewal.Token) is not long)
            {
                MarkLost();
                return;
            }

            lock (_leaseClock)
            {
                // A late reply cannot revive a holder already fenced by a request, the idle watchdog, or its old deadline.
                if (RemainingLeaseUnderLock() > TimeSpan.Zero)
                {
                    _lastRenewalStarted = started;
                }
            }
        }
        catch (Exception exception) when (IsOperationFailure(exception))
        {
            if (probing || !cancellationToken.IsCancellationRequested)
            {
                MarkLost();
            }
        }
        finally
        {
            if (entered)
            {
                _gate.Release();
            }
        }
    }

    /// <summary>Watches the local monotonic deadline independently of the SQL command and session gate.</summary>
    public async Task WatchExpiryAsync(CancellationToken cancellationToken)
    {
        TimeSpan remaining;
        while ((remaining = RemainingLease()) > TimeSpan.Zero)
        {
            await Task.Delay(remaining, cancellationToken);
        }
    }

    /// <summary>Clears the durable lease only after caller-proven drain and while the same lease can still be verified.</summary>
    public async Task<bool> TryReleaseDrainedAsync(CancellationToken cancellationToken)
    {
        if (RemainingLease() <= TimeSpan.Zero)
        {
            return false;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (RemainingLease() <= TimeSpan.Zero
                || !await OwnsSessionLockAsync(_session!, cancellationToken)
                || RemainingLease() <= TimeSpan.Zero)
            {
                return false;
            }

            await using SqlCommand command = LeaseCommand(
                _session!,
                """
                UPDATE dbo.TemplateAuthorityLease SET OwnerId = NULL, LeaseExpiresUtc = NULL, TakeoverNotBeforeUtc = NULL
                OUTPUT inserted.Generation
                WHERE
                """ + " " + OwnerMatches + " AND LeaseExpiresUtc > SYSUTCDATETIME();");
            return await command.ExecuteScalarAsync(cancellationToken) is long;
        }
        finally
        {
            _gate.Release();
        }
    }

    internal async Task RequireGenerationAsync(SqlTransaction transaction, CancellationToken cancellationToken)
    {
        RequireHeld();
        await using SqlCommand command = LeaseCommand(
            transaction.Connection!,
            """
            SELECT Generation FROM dbo.TemplateAuthorityLease WITH (UPDLOCK, HOLDLOCK)
            WHERE
            """ + " " + OwnerMatches + " AND LeaseExpiresUtc > SYSUTCDATETIME();");
        command.Transaction = transaction;
        if (await command.ExecuteScalarAsync(cancellationToken) is not long)
        {
            MarkLost();
            throw new InvalidOperationException(NotHeld);
        }
    }

    private async Task<object?> ClaimLeaseAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using SqlCommand command = LeaseCommand(
            connection,
            """
            DECLARE @now datetime2(7) = SYSUTCDATETIME();
            DECLARE @expires datetime2(7) = DATEADD(second, @lifetime, @now);
            UPDATE dbo.TemplateAuthorityLease
            SET OwnerId = @owner, Generation = Generation + 1, LeaseExpiresUtc = @expires,
                TakeoverNotBeforeUtc = DATEADD(second, @work, DATEADD(second, @lifetime, @expires))
            OUTPUT inserted.Generation
            WHERE LeaseId = 1 AND (OwnerId IS NULL OR TakeoverNotBeforeUtc <= @now);
            """);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private TimeSpan RemainingLease()
    {
        lock (_leaseClock)
        {
            return RemainingLeaseUnderLock();
        }
    }

    private TimeSpan RemainingLeaseUnderLock()
    {
        if (_held != 1)
        {
            return TimeSpan.Zero;
        }

        TimeSpan remaining = TimeSpan.FromSeconds(_lease.LifetimeSeconds - _lease.SafetyMarginSeconds)
            - Stopwatch.GetElapsedTime(_lastRenewalStarted);
        if (remaining <= TimeSpan.Zero)
        {
            Volatile.Write(ref _held, 2);
            _lost.TrySetResult();
        }

        return remaining;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers supply fixed SQL. All lease data is bound as parameters.")]
    private SqlCommand LeaseCommand(SqlConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add(new SqlParameter("@owner", SqlDbType.UniqueIdentifier) { Value = _owner });
        command.Parameters.Add(new SqlParameter("@generation", SqlDbType.BigInt) { Value = _generation });
        command.Parameters.Add(new SqlParameter("@lifetime", SqlDbType.Int) { Value = _lease.LifetimeSeconds });
        // Takeover must still allow for ordinary writers, which don't use the authority session's shorter timeout.
        command.Parameters.Add(new SqlParameter("@work", SqlDbType.Int) { Value = _ordinaryWriterCommandTimeout });
        return command;
    }
}
