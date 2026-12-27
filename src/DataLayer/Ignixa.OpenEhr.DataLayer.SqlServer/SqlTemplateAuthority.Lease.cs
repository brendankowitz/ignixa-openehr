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
    private VerificationDiagnostic? _uncertainty;
    private VerificationDiagnostic? _recovery;
    private string? _inFlightProbeStage;
    private bool _pendingProbeRecorded;

    /// <summary>Value-free evidence from the first loss or a recovered verification outage.</summary>
    public sealed record VerificationDiagnostic(
        string Reason, string Stage, string ProbeStage, string SqlErrors, TimeSpan RenewalAge, int Attempts);

    /// <summary>Gets the first terminal loss, if one was observed.</summary>
    public VerificationDiagnostic? LossDiagnostic { get; private set; }

    /// <summary>Consumes the most recent recovered verification outage.</summary>
    public VerificationDiagnostic? TakeRecoveryDiagnostic() => Interlocked.Exchange(ref _recovery, null);

    /// <summary>Fences this incarnation when its monitor cannot continue.</summary>
    public void FenceAfterMonitorFailure(Exception exception) => MarkLost("monitor-failed", "renew", SqlNumbers(exception));

    /// <summary>Renews the durable lease on the original session, retrying uncertainty within the old local window.</summary>
    public Task RenewAsync(CancellationToken cancellationToken) => VerifyUntilResolvedAsync("renew", renew: true, cancellationToken);

    private static string SqlNumbers(Exception exception) => exception is SqlException sql
        ? string.Join(",", sql.Errors.Cast<SqlError>().Take(8).Select(error => error.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)))
        : string.Empty;

    private async Task<bool> ProbeAsync(string stage, bool renew)
    {
        TimeSpan remaining = RemainingLease();
        if (remaining <= TimeSpan.Zero)
        {
            return true;
        }

        using var cutoff = new CancellationTokenSource(remaining);
        lock (_leaseClock)
        {
            _inFlightProbeStage = stage;
            _pendingProbeRecorded = false;
        }
        try
        {
            return await ProbeSessionAsync(stage, renew, cutoff.Token);
        }
        catch (Exception exception) when (IsOperationFailure(exception) && _session is { State: ConnectionState.Closed or ConnectionState.Broken })
        {
            if (RemainingLease() > TimeSpan.Zero)
            {
                MarkLost("session-unavailable", stage, SqlNumbers(exception), stage);
            }

            return true;
        }
        catch (Exception exception) when (exception is SqlException or TimeoutException or OperationCanceledException)
        {
            return RecordSqlFailure(stage, exception);
        }
        catch (Exception exception)
        {
            MarkLost("monitor-failed", stage, SqlNumbers(exception), stage);
            throw;
        }
        finally
        {
            lock (_leaseClock)
            {
                _inFlightProbeStage = null;
            }
        }
    }

    private async Task<bool> ProbeSessionAsync(string stage, bool renew, CancellationToken cancellationToken)
    {
        SqlConnection session = _session!;
        if (session.State is ConnectionState.Closed or ConnectionState.Broken)
        {
            MarkLost("session-unavailable", stage);
            return true;
        }

        bool ownsLock = await OwnsSessionLockAsync(session, cancellationToken, probe: true);
        cancellationToken.ThrowIfCancellationRequested();
        if (!ownsLock)
        {
            MarkLost("session-lock-missing", stage);
            return true;
        }

        if (RemainingLease() <= TimeSpan.Zero)
        {
            return true;
        }

        long started = Stopwatch.GetTimestamp();
        await using SqlCommand command = LeaseCommand(
            session,
            renew
                ?
                """
                DECLARE @now datetime2(7) = SYSUTCDATETIME();
                DECLARE @expires datetime2(7) = DATEADD(second, @lifetime, @now);
                UPDATE dbo.TemplateAuthorityLease
                SET LeaseExpiresUtc = @expires, TakeoverNotBeforeUtc = DATEADD(second, @work, DATEADD(second, @lifetime, @expires))
                OUTPUT inserted.Generation
                WHERE
                """ + " " + OwnerMatches + " AND LeaseExpiresUtc > @now;"
                : "SELECT Generation FROM dbo.TemplateAuthorityLease WITH (READCOMMITTEDLOCK) WHERE "
                    + OwnerMatches + " AND LeaseExpiresUtc > SYSUTCDATETIME();");
        command.CommandTimeout = 0;
        object? generation = await command.ExecuteScalarAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (generation is not long)
        {
            MarkLost("lease-row-not-owned-or-expired", stage);
            return true;
        }

        lock (_leaseClock)
        {
            // A late or canceled acknowledgement never extends the old local window.
            bool held = RemainingLeaseUnderLock() > TimeSpan.Zero;
            _inFlightProbeStage = null;
            if (held && !_stopping.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_uncertainty is { } recovered)
                {
                    Interlocked.Exchange(ref _recovery, recovered with { RenewalAge = Stopwatch.GetElapsedTime(_lastRenewalStarted) });
                    _uncertainty = null;
                }

                if (renew)
                {
                    _lastRenewalStarted = started;
                }
            }
        }

        return true;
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

        if (!await _gate.WaitAsync(RetryPause, cancellationToken))
        {
            // Give a normally completing probe time to yield, but don't wait out a stalled command at shutdown.
            return false;
        }

        Task<bool> release = ReleaseDrainedLeaseAsync(cancellationToken);
        try
        {
            return await release.WaitAsync(cancellationToken);
        }
        finally
        {
            ReleaseGateAfter(release);
        }
    }

    private async Task<bool> ReleaseDrainedLeaseAsync(CancellationToken cancellationToken)
    {
        if (RemainingLease() <= TimeSpan.Zero
            || !await OwnsSessionLockAsync(_session!, cancellationToken)
            || RemainingLease() <= TimeSpan.Zero)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        await using SqlCommand command = LeaseCommand(
            _session!,
            """
            UPDATE dbo.TemplateAuthorityLease SET OwnerId = NULL, LeaseExpiresUtc = NULL, TakeoverNotBeforeUtc = NULL
            OUTPUT inserted.Generation
            WHERE
            """ + " " + OwnerMatches + " AND LeaseExpiresUtc > SYSUTCDATETIME();");
        return await command.ExecuteScalarAsync(cancellationToken) is long;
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
            MarkLost("lease-row-not-owned-or-expired", "check");
            throw new InvalidOperationException(NotHeld);
        }

        RequireHeld();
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

    private TimeSpan RemainingLease(string stage = "cutoff")
    {
        lock (_leaseClock)
        {
            return RemainingLeaseUnderLock(stage);
        }
    }

    private TimeSpan RemainingLeaseUnderLock(string stage = "cutoff")
    {
        if (_held != 1)
        {
            return TimeSpan.Zero;
        }

        TimeSpan remaining = TimeSpan.FromSeconds(_lease.LifetimeSeconds - _lease.SafetyMarginSeconds)
            - Stopwatch.GetElapsedTime(_lastRenewalStarted);
        if (remaining <= TimeSpan.Zero)
        {
            MarkLostUnderLock("local-cutoff", stage, _uncertainty?.SqlErrors ?? string.Empty);
        }

        return remaining;
    }

    private void MarkLost(string reason, string stage, string sqlErrors = "", string? probeStage = null)
    {
        lock (_leaseClock)
        {
            MarkLostUnderLock(reason, stage, sqlErrors, probeStage);
        }
    }

    private void MarkLostUnderLock(string reason, string stage, string sqlErrors, string? probeStage = null)
    {
        if (_held == 1)
        {
            probeStage ??= _inFlightProbeStage ?? _uncertainty?.ProbeStage ?? "none";
            bool countCurrent = !_pendingProbeRecorded && (reason != "local-cutoff" || _inFlightProbeStage is not null);
            LossDiagnostic = new VerificationDiagnostic(reason, stage, probeStage, sqlErrors, Stopwatch.GetElapsedTime(_lastRenewalStarted),
                (_uncertainty?.Attempts ?? 0) + (countCurrent ? 1 : 0));
            Volatile.Write(ref _held, 2);
            Interlocked.Exchange(ref _recovery, null);
            _lost.TrySetResult();
        }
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
