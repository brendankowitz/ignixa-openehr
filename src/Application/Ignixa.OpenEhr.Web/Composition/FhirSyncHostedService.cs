// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Medino;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Runs the FHIR sync job: once the host has started (<see cref="IHostApplicationLifetime.ApplicationStarted"/>), one loop
/// per tenant of <see cref="FhirSyncSettings.Tenants"/> whose <see cref="FhirSyncTenant.Enabled"/> is true, each sending
/// <see cref="RunFhirSyncCommand"/> in a fresh DI scope, then waiting the tenant's <see cref="FhirSyncTenant.Interval"/>
/// (on <see cref="TimeProvider"/>), until the host stops.
/// </summary>
/// <remarks>
/// <para>
/// The interval is measured from the end of a run, so the runs of one tenant never overlap in this process. Nothing
/// serializes runs across processes: the Application requires at most one run per tenant at a time across every instance
/// (F171), which the operator ensures by running the job for a tenant on one instance only (the Api README).
/// </para>
/// <para>
/// Nothing a run logs is a source value. A run is logged at Information with its summary (counts, window, fixed
/// sentences); a refusal (a problem: storage that cannot run the job, a tenant without an engine or with a template its
/// engine does not map) at Warning with its fixed text; an exception (a store failure, a bug) at Error as the type of
/// every exception in its chain and either its stack frames as method signatures or, for a database failure, its error
/// numbers (<see cref="ExceptionDescription"/>), never its messages or the exception itself. Anything else a turn throws
/// (a log sink that fails, say) is logged the same way as a fault of the turn, and a failure to log that is dropped. Each
/// is followed by the next
/// run after the interval: a failing tenant never stops the host or another tenant's loop. The host's stop cancels a run
/// in progress (the Application propagates the cancellation, or a store throws its own exception for the canceled command)
/// and ends every loop without logging.
/// </para>
/// <para>
/// Before each run it checks the process-wide HTTP EventSources that would record the run's request URLs, headers or
/// bodies (<see cref="SensitiveHttpEventSources"/>: <c>System.Net.Http</c> and
/// <c>Private.InternalDiagnostics.System.Net.Http</c>, <c>.Sockets</c>, <c>.Security</c> and <c>.Quic</c>): while one is
/// enabled the job pauses, failing closed: the run is skipped with one Error naming the source, and the next interval
/// checks again. The check is best-effort, once per run: a session attached during a run sees the rest of that run.
/// </para>
/// </remarks>
internal sealed partial class FhirSyncHostedService(
    FhirSyncSettings settings,
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    IDatabaseErrorDescriber databaseErrors,
    ILogger<FhirSyncHostedService> logger) : BackgroundService
{
    private SqlTemplateAuthority? _authority;

    // The SQL coordinator is the sole starter on this path and has already reconciled and bootstrapped.
    internal Task StartWithAuthorityAsync(SqlTemplateAuthority authority, CancellationToken cancellationToken)
    {
        _authority = authority;
        return StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        FhirSyncTenant[] tenants = [.. settings.Tenants.Where(tenant => tenant.Enabled).OrderBy(tenant => tenant.TenantId.Value)];
        if (tenants.Length == 0)
        {
            return;
        }

        try
        {
            await WhenStartedAsync(stoppingToken);
            await Task.WhenAll(tenants.Select(tenant => RunTenantAsync(tenant, stoppingToken)));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped: every loop ends here, without logging.
        }
    }

    private static string Describe(OpenEhrProblem problem) => problem switch
    {
        OpenEhrProblem.NotSupported notSupported => notSupported.Message,
        OpenEhrProblem.Invalid invalid => string.Join(" ", invalid.Errors),
        _ => $"The run returned {problem.GetType().Name}.",
    };

    private static string Instant(DateTimeOffset instant) => instant.ToString("O", CultureInfo.InvariantCulture);

    // Completes when the host has started; canceled when it stops first.
    private async Task WhenStartedAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        using CancellationTokenRegistration onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
        await started.Task;
    }

    // One tenant's runs, one after another; throws only the host's cancellation. Anything else a turn throws (the guard,
    // or a log sink failing while the run is logged) is logged as its types and frames and the next turn follows: one
    // exception ending the loop would stop the tenant's sync silently, and with one tenant fault ExecuteAsync, which
    // stops the host and logs the exception, message and all.
    private async Task RunTenantAsync(FhirSyncTenant tenant, CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await RunOnceAsync(tenant, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                LogTurnFault(tenant.TenantId.Value, exception);
            }

            await Task.Delay(tenant.Interval, timeProvider, stoppingToken);
        }
    }

    // The fault may be the log failing, so logging it can fail too; that failure is dropped (as StartupFailure drops one)
    // so the loop goes on, and the next turn logs as usual.
    private void LogTurnFault(int tenantId, Exception exception)
    {
        try
        {
            TurnFault(logger, tenantId, ExceptionDescription.TypeNames(exception), ExceptionDescription.StackFrames(exception));
        }
        catch (Exception)
        {
        }
    }

    private async Task RunOnceAsync(FhirSyncTenant tenant, CancellationToken stoppingToken)
    {
        int tenantId = tenant.TenantId.Value;

        // Checked before every run, since a session can start at any time; the run it skips is this interval's only one.
        if (SensitiveHttpEventSources.FirstEnabled(out bool missing) is { } eventSource)
        {
            if (missing)
            {
                EventSourceNotFound(logger, tenantId, eventSource);
            }
            else
            {
                EventSourceEnabled(logger, tenantId, eventSource);
            }

            return;
        }

        OpenEhrResult<FhirSyncRunView> result;
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            if (_authority is { IsHeld: false })
            {
                return;
            }

            result = await mediator.SendAsync(new RunFhirSyncCommand(tenant.TenantId), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping, and the run failed because of it: a store canceling its command throws its own
            // exception (a SqlException for a canceled command, say), not a cancellation. A quiet stop, like one.
            throw new OperationCanceledException(stoppingToken);
        }
        catch (Exception exception)
        {
            LogFailure(tenantId, exception);
            return;
        }

        if (!result.IsSuccess)
        {
            Refused(logger, tenantId, Describe(result.Problem));
            return;
        }

        FhirSyncRunView run = result.Value;
        FhirSyncCounts counts = run.Counts;
        Ran(
            logger,
            tenantId,
            run.Outcome,
            Instant(run.Window.Start),
            Instant(run.Window.End),
            run.PagesRead,
            counts.Committed,
            counts.Updated,
            counts.Replayed,
            counts.Deleted,
            counts.Skipped,
            counts.Failed,
            counts.Poison,
            counts.Deferred,
            counts.Lossy,
            run.CheckpointAdvanced,
            run.Reason,
            run.ForeignEntryError);
    }

    private void LogFailure(int tenantId, Exception exception)
    {
        bool involvesDatabase = ExceptionDescription.InvolvesDatabase(exception);
        if (ExceptionDescription.Find<StoredTemplateUnparseableException>(exception) is { } templateFailure)
        {
            string diagnostics = involvesDatabase
                ? $"Database error numbers: {ExceptionDescription.DatabaseErrorNumbers(exception, databaseErrors)}."
                : $"Stack frames:{ExceptionDescription.StackFrames(exception)}";
            StoredTemplateFailure(logger, tenantId, templateFailure.TemplateId, ExceptionDescription.TypeNames(exception), diagnostics);
        }
        else if (involvesDatabase)
        {
            DatabaseFailure(
                logger, tenantId, ExceptionDescription.TypeNames(exception), ExceptionDescription.DatabaseErrorNumbers(exception, databaseErrors));
        }
        else
        {
            Failure(logger, tenantId, ExceptionDescription.TypeNames(exception), ExceptionDescription.StackFrames(exception));
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "FHIR sync run of tenant {TenantId}: {Outcome}, window {WindowStart} to {WindowEnd}, {PagesRead} pages read; "
            + "{Committed} committed, {Updated} updated, {Replayed} replayed, {Deleted} deleted, {Skipped} skipped, {Failed} failed, "
            + "{Poison} poison, {Deferred} deferred, {Lossy} lossy; checkpoint advanced {CheckpointAdvanced}. Reason: {Reason} "
            + "Foreign entry error: {ForeignEntryError}")]
    private static partial void Ran(
        ILogger logger,
        int tenantId,
        FhirSyncRunOutcome outcome,
        string windowStart,
        string windowEnd,
        int pagesRead,
        int committed,
        int updated,
        int replayed,
        int deleted,
        int skipped,
        int failed,
        int poison,
        int deferred,
        int lossy,
        bool checkpointAdvanced,
        string? reason,
        string? foreignEntryError);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "The FHIR sync job did not run for tenant {TenantId}; it tries again after its interval. {Problem}")]
    private static partial void Refused(ILogger logger, int tenantId, string problem);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "The FHIR sync run of tenant {TenantId} failed; it tries again after its interval. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}")]
    private static partial void Failure(ILogger logger, int tenantId, string exceptionTypes, string stackFrames);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "The FHIR sync run of tenant {TenantId} failed; it tries again after its interval. Template id: {TemplateId}. Exception types: {ExceptionTypes}. {Diagnostics}")]
    private static partial void StoredTemplateFailure(ILogger logger, int tenantId, string templateId, string exceptionTypes, string diagnostics);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Error,
        Message = "The FHIR sync run of tenant {TenantId} failed; it tries again after its interval. Exception types: {ExceptionTypes}. Database error numbers: {DatabaseErrorNumbers}.")]
    private static partial void DatabaseFailure(ILogger logger, int tenantId, string exceptionTypes, string databaseErrorNumbers);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Error,
        Message = "The FHIR sync job did not run for tenant {TenantId}: the {EventSource} EventSource is enabled, and it would record the sync job's request URLs or headers. It tries again after its interval.")]
    private static partial void EventSourceEnabled(ILogger logger, int tenantId, string eventSource);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Error,
        Message = "The FHIR sync job did not run for tenant {TenantId}: the {EventSource} EventSource could not be found to check that it is disabled. It tries again after its interval.")]
    private static partial void EventSourceNotFound(ILogger logger, int tenantId, string eventSource);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Error,
        Message = "The FHIR sync job's turn for tenant {TenantId} faulted unexpectedly; it tries again after its interval. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}")]
    private static partial void TurnFault(ILogger logger, int tenantId, string exceptionTypes, string stackFrames);
}
