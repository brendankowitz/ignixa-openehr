// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Single-incarnation database authority for a hosted SQL template store.</summary>
/// <remarks>
/// The async gate owns all use of the nonpooled session. The only lock order is this gate, then a transaction-owned
/// tenant lock. Uncertainty does not extend the local lease window and is not permission to reconnect.
/// </remarks>
public sealed partial class SqlTemplateAuthority : IDisposable
{
    private const string Resource = "Ignixa.OpenEhr.TemplateAuthority";
    private const string NotHeld = "SQL template authority is not available.";
    private static readonly TimeSpan VerificationDeadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed",
        Justification = "No wait handle is allocated. Detached probe and queued waiters can still use the managed semaphore after disposal.")]
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _leaseClock = new();
    private readonly TaskCompletionSource _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationToken _stopping;
    private readonly string _dedicatedConnectionString;
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed",
        Justification = "DisposeIdleSession disposes this connection under the gate, immediately or after the outstanding command finishes.")]
    private SqlConnection? _session;
    private long _generation;
    private long _lastRenewalStarted;
    private int _held;
    private int _disposed;

    /// <summary>Creates a closed authority targeted at the store's single hosted database.</summary>
    public SqlTemplateAuthority(
        string connectionString,
        string pendingOwnerPrefix,
        string stableOwner,
        CancellationToken stoppingToken,
        SqlTemplateLeaseOptions? lease = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentException.ThrowIfNullOrEmpty(pendingOwnerPrefix);
        ArgumentException.ThrowIfNullOrEmpty(stableOwner);
        ConnectionString = connectionString;
        PendingOwnerPrefix = pendingOwnerPrefix;
        StableOwner = stableOwner;
        _stopping = stoppingToken;
        var dedicated = new SqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
            ConnectRetryCount = 0,
            Enlist = false,
        };
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dedicated.CommandTimeout, nameof(connectionString));
        _ordinaryWriterCommandTimeout = dedicated.CommandTimeout;
        _lease = lease ?? new SqlTemplateLeaseOptions();
        // Leave a full renewal interval before the local cutoff; the lease timing validation guarantees
        // a positive whole-second timeout even for the shortest permitted lease.
        dedicated.CommandTimeout = Math.Min(
            _ordinaryWriterCommandTimeout, _lease.LifetimeSeconds - _lease.SafetyMarginSeconds - _lease.RenewalIntervalSeconds - 1);
        _dedicatedConnectionString = dedicated.ConnectionString;
    }

    /// <summary>True only between acquisition and loss or shutdown.</summary>
    public bool IsHeld => RemainingLease("admission") > TimeSpan.Zero && !_stopping.IsCancellationRequested;

    /// <summary>Gets the cadence for renewing the held lease.</summary>
    public TimeSpan RenewalInterval => TimeSpan.FromSeconds(_lease.RenewalIntervalSeconds);

    /// <summary>Completes on definite loss or expiry of the local lease window, not on normal shutdown.</summary>
    public Task Lost => _lost.Task;

    internal string ConnectionString { get; }

    internal string PendingOwnerPrefix { get; }

    internal string StableOwner { get; }

    internal bool PreviouslyHeld => Volatile.Read(ref _held) != 0;

    /// <summary>Attempts to acquire the lock without waiting for another holder. False means contention.</summary>
    /// <remarks>A failed connection attempt can be retried by the host, but an acquired incarnation cannot.</remarks>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The gate transfers the successfully acquired connection to this disposable authority; the finally disposes all rejected candidates.")]
    public async Task<bool> TryAcquireAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (PreviouslyHeld)
            {
                throw new InvalidOperationException(NotHeld);
            }

            SqlConnection? candidate = new(_dedicatedConnectionString);
            try
            {
                await candidate.OpenAsync(cancellationToken);
                await using SqlCommand command = AuthorityCommand(
                    candidate,
                    """
                    DECLARE @result int;
                    EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = N'Exclusive',
                        @LockOwner = N'Session', @LockTimeout = 0, @DbPrincipal = N'public';
                    SELECT @result;
                    """);
                int result = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
                if (result == -1)
                {
                    return false;
                }

                if (result < 0)
                {
                    throw new InvalidOperationException(NotHeld);
                }

                long started = Stopwatch.GetTimestamp();
                if (await ClaimLeaseAsync(candidate, cancellationToken) is not long generation)
                {
                    return false;
                }

                _session = candidate;
                candidate = null;
                _generation = generation;
                lock (_leaseClock)
                {
                    ObjectDisposedException.ThrowIf(_disposed != 0, this);
                    _lastRenewalStarted = started;
                    Volatile.Write(ref _held, 1);
                }

                return true;
            }
            finally
            {
                if (candidate is not null)
                {
                    await candidate.DisposeAsync();
                }
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <summary>Probes the owning session even when the host is idle.</summary>
    public Task CheckAsync(CancellationToken cancellationToken) => VerifyUntilResolvedAsync("check", renew: false, cancellationToken);

    private async Task VerifyUntilResolvedAsync(string stage, bool renew, CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping);
        while (RemainingLease() > TimeSpan.Zero && !stopping.IsCancellationRequested)
        {
            if (await VerifyAttemptAsync(stage, renew, stopping.Token))
            {
                return;
            }

            TimeSpan remaining = RemainingLease();
            if (remaining <= TimeSpan.Zero || stopping.IsCancellationRequested)
            {
                return;
            }

            await Task.Delay(remaining < RetryPause ? remaining : RetryPause, stopping.Token);
        }
    }

    private async Task<bool> VerifyAttemptAsync(string stage, bool renew, CancellationToken cancellationToken)
    {
        using var deadline = VerificationBudget(cancellationToken);
        bool entered = false;
        Task<bool>? probe = null;
        try
        {
            try
            {
                await _gate.WaitAsync(deadline.Token);
                entered = true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return RemainingLease() <= TimeSpan.Zero;
            }

            deadline.Token.ThrowIfCancellationRequested();
            probe = ProbeAsync(stage, renew);
            try
            {
                return await probe.WaitAsync(deadline.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                RecordPendingProbe(stage);
                using var cutoff = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cutoff.CancelAfter(TimeSpan.FromTicks(Math.Max(0, RemainingLease().Ticks)));
                try
                {
                    return await probe.WaitAsync(cutoff.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return RemainingLease() <= TimeSpan.Zero;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return RemainingLease() <= TimeSpan.Zero;
        }
        finally
        {
            if (entered)
            {
                ReleaseGateAfter(probe);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_leaseClock)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            Volatile.Write(ref _held, 2);
        }

        DisposeIdleSession();
    }

    internal async Task<T> RunAsync<T>(Func<SqlConnection, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        RequireHeld();
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping);
        using var verification = VerificationBudget(operation.Token);
        bool entered = false;
        Task<bool>? probe = null;
        try
        {
            try
            {
                await _gate.WaitAsync(verification.Token);
                entered = true;
                verification.Token.ThrowIfCancellationRequested();
                RequireHeld();
                probe = ProbeAsync("check", renew: false);
                if (!await probe.WaitAsync(verification.Token))
                {
                    throw new TemplateLifecycleContentionException();
                }
            }
            catch (OperationCanceledException) when (!operation.IsCancellationRequested)
            {
                if (probe is not null)
                {
                    RecordPendingProbe("check");
                }

                RequireHeld();
                throw new TemplateLifecycleContentionException();
            }

            operation.Token.ThrowIfCancellationRequested();
            RequireHeld();

            try
            {
                return await work(_session!, operation.Token);
            }
            catch (Exception exception) when (IsOperationFailure(exception))
            {
                // A transaction refusal is not a failed verification. The next entry always probes afresh.
                if (_session is { State: ConnectionState.Closed or ConnectionState.Broken })
                {
                    MarkLost("session-unavailable", "check", SqlNumbers(exception), "check");
                }

                throw;
            }
        }
        finally
        {
            if (entered)
            {
                ReleaseGateAfter(probe);
            }
        }
    }

    internal static bool IsOperationFailure(Exception exception) =>
        exception is SqlException or InvalidOperationException or OperationCanceledException or TimeoutException;

    internal void RequireHeld()
    {
        if (!IsHeld)
        {
            throw new InvalidOperationException(NotHeld);
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Both callers supply literal SQL. The resource is bound as a parameter.")]
    private static SqlCommand AuthorityCommand(SqlConnection session, string sql)
    {
        var command = session.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = Math.Min(session.CommandTimeout, (int)VerificationDeadline.TotalSeconds);
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = Resource });
        return command;
    }

    private CancellationTokenSource VerificationBudget(CancellationToken cancellationToken)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(AttemptBudget());
        return deadline;
    }

    private TimeSpan AttemptBudget() => TimeSpan.FromTicks(Math.Clamp(RemainingLease().Ticks, 0, VerificationDeadline.Ticks));

    /// <summary>Recognizes bounded SQL contention already retried by template reconciliation.</summary>
    public static bool IsVerificationContention(Exception exception) =>
        exception is OperationCanceledException or TimeoutException or SqlException { Number: -2 or 1205 or 1222 };

    private void ReleaseGateAfter(Task? command)
    {
        if (command is null || command.IsCompletedSuccessfully)
        {
            ReleaseGate();
        }
        else
        {
            // SqlClient may still be using the non-MARS session after the waiter has left.
            _ = ObserveCommandAndReleaseAsync(command);
        }
    }

    private async Task ObserveCommandAndReleaseAsync(Task command)
    {
        try
        {
            await command;
        }
        catch (Exception)
        {
            // Probes fence on unexpected faults; a detached drained release leaves takeover to SQL.
        }
        finally
        {
            ReleaseGate();
        }
    }

    private void ReleaseGate()
    {
        _gate.Release();
        if (Volatile.Read(ref _disposed) != 0)
        {
            DisposeIdleSession();
        }
    }

    private void DisposeIdleSession()
    {
        if (!_gate.Wait(0))
        {
            return;
        }

        try
        {
            Interlocked.Exchange(ref _session, null)?.Dispose();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void RecordPendingProbe(string stage)
    {
        lock (_leaseClock)
        {
            if (_inFlightProbeStage == stage && !_pendingProbeRecorded && RemainingLeaseUnderLock() > TimeSpan.Zero)
            {
                RecordUncertaintyUnderLock(stage, "verification-timeout-or-contention", "");
                _pendingProbeRecorded = true;
            }
        }
    }

    private bool RecordSqlFailure(string stage, Exception exception)
    {
        lock (_leaseClock)
        {
            if (RemainingLeaseUnderLock() <= TimeSpan.Zero)
            {
                return true;
            }

            RecordUncertaintyUnderLock(stage,
                IsVerificationContention(exception) ? "verification-timeout-or-contention" : "sql-error-unclassified",
                SqlNumbers(exception));
            return false;
        }
    }

    private void RecordUncertaintyUnderLock(string stage, string reason, string sqlErrors)
    {
        _uncertainty = new VerificationDiagnostic(reason, stage, stage,
            sqlErrors.Length > 0 ? sqlErrors : _uncertainty?.SqlErrors ?? string.Empty,
            Stopwatch.GetElapsedTime(_lastRenewalStarted), (_uncertainty?.Attempts ?? 0) + (_pendingProbeRecorded ? 0 : 1));
    }

    private static async Task<bool> OwnsSessionLockAsync(SqlConnection connection, CancellationToken cancellationToken, bool probe = false)
    {
        await using SqlCommand command = AuthorityCommand(connection, "SELECT APPLOCK_MODE(N'public', @resource, N'Session');");
        if (probe)
        {
            command.CommandTimeout = 0;
        }

        return await command.ExecuteScalarAsync(cancellationToken) is "Exclusive";
    }
}
