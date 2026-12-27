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

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _leaseClock = new();
    private readonly TaskCompletionSource _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationToken _stopping;
    private readonly string _dedicatedConnectionString;
    private SqlConnection? _session;
    private long _generation;
    private long _lastRenewalStarted;
    private int _held;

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
            _gate.Release();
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
        long started = Stopwatch.GetTimestamp();
        TimeSpan budget = AttemptBudget();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(budget);
        bool entered = false;
        Interlocked.Increment(ref _activeVerifications);
        try
        {
            await _gate.WaitAsync(deadline.Token);
            entered = true;
            if (RemainingLease() <= TimeSpan.Zero)
            {
                return true;
            }

            if (!renew)
            {
                return await ProbeAsync(stage, renew: false, deadline.Token);
            }

            // Shutdown can stop waiting for the gate, but must not abandon an issued renewal.
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan available = budget - Stopwatch.GetElapsedTime(started);
            if (available <= TimeSpan.Zero)
            {
                throw new TimeoutException(NotHeld);
            }

            using var renewal = new CancellationTokenSource(available);
            return await ProbeAsync(stage, renew: true, renewal.Token);
        }
        catch (Exception exception) when (IsVerificationFailure(exception))
        {
            return ObserveVerificationFailure(stage, entered, exception, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _activeVerifications);
            if (entered)
            {
                _gate.Release();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_leaseClock)
        {
            Volatile.Write(ref _held, 2);
        }

        _session?.Dispose();
        _gate.Dispose();
    }

    internal async Task<T> RunAsync<T>(Func<SqlConnection, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        RequireHeld();
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping);
        using var verification = VerificationBudget(operation.Token);
        bool entered = false;
        try
        {
            try
            {
                await _gate.WaitAsync(verification.Token);
                entered = true;
                if (IsHeld)
                {
                    await ProbeAsync("check", renew: false, verification.Token);
                }
            }
            catch (Exception exception) when (IsVerificationFailure(exception))
            {
                ObserveVerificationFailure("check", entered, exception, operation.Token);
                operation.Token.ThrowIfCancellationRequested();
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
                // Transaction/command failure is not itself proof the session was lost. Probe after transaction disposal,
                // using a deadline independent of the request, before permitting any subsequent work on the session.
                await VerifyAfterWorkFailureAsync();
                throw;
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

    private static bool IsVerificationFailure(Exception exception) =>
        IsOperationFailure(exception) && exception is not ObjectDisposedException;

    private async Task VerifyAfterWorkFailureAsync()
    {
        if (!IsHeld)
        {
            return;
        }

        using var probe = VerificationBudget(_stopping);
        try
        {
            await ProbeAsync("check", renew: false, probe.Token);
        }
        catch (Exception exception) when (IsVerificationFailure(exception))
        {
            if (!_stopping.IsCancellationRequested)
            {
                ObserveVerificationFailure("check", entered: true, exception, CancellationToken.None);
            }
        }
    }

    private bool ObserveVerificationFailure(string stage, bool entered, Exception exception, CancellationToken cancellationToken)
    {
        if (entered && _session is { State: ConnectionState.Closed or ConnectionState.Broken })
        {
            MarkLost("session-unavailable", stage, SqlNumbers(exception));
            return true;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        // An unclassified SQL error does not prove ownership was lost; it also cannot authorize work.
        if (!IsVerificationContention(exception) && exception is not SqlException)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(exception);
        }

        lock (_leaseClock)
        {
            if (RemainingLeaseUnderLock(stage) <= TimeSpan.Zero)
            {
                return true;
            }

            _uncertainty = new VerificationDiagnostic(
                IsVerificationContention(exception) ? "verification-timeout-or-contention" : "sql-error-unclassified",
                stage, stage, SqlNumbers(exception), Stopwatch.GetElapsedTime(_lastRenewalStarted), (_uncertainty?.Attempts ?? 0) + 1);
            return false;
        }
    }

    private static async Task<bool> OwnsSessionLockAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using SqlCommand command = AuthorityCommand(connection, "SELECT APPLOCK_MODE(N'public', @resource, N'Session');");
        return await command.ExecuteScalarAsync(cancellationToken) is "Exclusive";
    }
}
