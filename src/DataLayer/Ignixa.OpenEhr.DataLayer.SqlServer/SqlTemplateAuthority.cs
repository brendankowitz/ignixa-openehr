// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Single-incarnation database authority for a hosted SQL template store.</summary>
/// <remarks>
/// The async gate owns all use of the nonpooled session. The only lock order is this gate, then a transaction-owned
/// tenant lock. A timeout verifying authority (including waiting for the gate) is terminal, not permission to reconnect.
/// </remarks>
public sealed partial class SqlTemplateAuthority : IDisposable
{
    private const string Resource = "Ignixa.OpenEhr.TemplateAuthority";
    private const string NotHeld = "SQL template authority is not available.";
    private static readonly TimeSpan VerificationDeadline = TimeSpan.FromSeconds(5);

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
    public bool IsHeld => RemainingLease() > TimeSpan.Zero && !_stopping.IsCancellationRequested;

    /// <summary>Gets the cadence for renewing the held lease.</summary>
    public TimeSpan RenewalInterval => TimeSpan.FromSeconds(_lease.RenewalIntervalSeconds);

    /// <summary>Completes on the first observed loss or uncertainty, not on normal shutdown.</summary>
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
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping);
        deadline.CancelAfter(VerificationDeadline);
        try
        {
            await _gate.WaitAsync(deadline.Token);
            try
            {
                await VerifyAsync(deadline.Token);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_stopping.IsCancellationRequested)
        {
            MarkLost();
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
        await _gate.WaitAsync(operation.Token);
        try
        {
            await VerifyWithDeadlineAsync();

            RequireHeld();

            try
            {
                return await work(_session!, operation.Token);
            }
            catch (Exception exception) when (IsOperationFailure(exception))
            {
                // Transaction/command failure is not itself proof the session was lost. Probe after transaction disposal,
                // using a deadline independent of the request, before permitting any subsequent work on the session.
                await VerifyWithDeadlineAsync();
                throw;
            }
        }
        finally
        {
            _gate.Release();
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

    private async Task VerifyWithDeadlineAsync()
    {
        using var probe = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
        probe.CancelAfter(VerificationDeadline);
        await VerifyAsync(probe.Token);
    }

    private async Task VerifyAsync(CancellationToken cancellationToken)
    {
        if (!IsHeld)
        {
            return;
        }

        try
        {
            if (await OwnsSessionLockAsync(_session!, cancellationToken))
            {
                return;
            }
        }
        catch (Exception exception) when (IsOperationFailure(exception))
        {
            // A broken session, a failed probe, or a timed-out probe are all uncertainty.
        }

        MarkLost();
    }

    private void MarkLost()
    {
        lock (_leaseClock)
        {
            if (_held == 1)
            {
                Volatile.Write(ref _held, 2);
                _lost.TrySetResult();
            }
        }
    }

    private static async Task<bool> OwnsSessionLockAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using SqlCommand command = AuthorityCommand(connection, "SELECT APPLOCK_MODE(N'public', @resource, N'Session');");
        return await command.ExecuteScalarAsync(cancellationToken) is "Exclusive";
    }
}
