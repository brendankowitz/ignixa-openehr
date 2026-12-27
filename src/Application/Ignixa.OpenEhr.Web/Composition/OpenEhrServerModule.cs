// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Autofac;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Composes the server behind the Api: the Application layer with the bound <see cref="OpenEhrApplicationOptions"/>,
/// <see cref="FhirIntegrationOptions"/> and <see cref="FhirSyncOptions"/>, and the data layer chosen by <c>OpenEhr:Storage:Provider</c>. This is the one
/// place a storage provider is selected and registered. Pair it with
/// <see cref="OpenEhrServerServiceCollectionExtensions.AddOpenEhrServer"/>.
/// </summary>
internal sealed partial class OpenEhrServerModule(IConfiguration configuration) : Module
{
    /// <inheritdoc />
    /// <exception cref="Microsoft.Extensions.Options.OptionsValidationException">The storage settings are not valid.</exception>
    protected override void Load(ContainerBuilder builder)
    {
        // Registered before the Application module, whose IfNotRegistered default is then skipped. Resolving it runs the
        // options setup and validator, and the module resolves the system id provider while the container is built, so
        // invalid settings fail the host build with an OptionsValidationException.
        builder.Register(context => context.Resolve<IOptions<OpenEhrApplicationOptions>>().Value)
            .As<OpenEhrApplicationOptions>()
            .SingleInstance();

        // Application builds the AQL snapshot (including its cross-property check) from the configured instance.
        builder.Register(context => context.Resolve<IOptions<AqlGuardrailOptions>>().Value).SingleInstance();
        builder.Register(context => context.Resolve<IOptions<DirectoryGuardrailOptions>>().Value).SingleInstance();
        builder.Register(context => context.Resolve<IOptions<TemplateUploadOptions>>().Value).SingleInstance();
        builder.Register(context => context.Resolve<IOptions<SdtOptions>>().Value).SingleInstance();

        // Likewise for the FHIR integration: the module snapshots these options into FhirIntegrationSettings while the
        // container is built, so a malformed OpenEhr:FhirIntegration section fails the host build.
        builder.Register(context => context.Resolve<IOptions<FhirIntegrationOptions>>().Value)
            .As<FhirIntegrationOptions>()
            .SingleInstance();

        // And for the FHIR sync job, whose options the module snapshots into FhirSyncSettings over the integration's.
        builder.Register(context => context.Resolve<IOptions<FhirSyncOptions>>().Value)
            .As<FhirSyncOptions>()
            .SingleInstance();

        if (ConfiguredPurgeKeys.Read(configuration) is { } purgeKeys)
        {
            builder.RegisterInstance(purgeKeys).AsSelf().As<IPurgeKeyProvider>();
        }

        builder.RegisterModule<OpenEhrApplicationModule>();

        // Both providers: the exception middleware and the schema deployment log a database failure as its error numbers.
        builder.RegisterType<SqlClientDatabaseErrorDescriber>().As<IDatabaseErrorDescriber>().SingleInstance();

        // The provider decides which registrations exist, so it is read now, by the same setup as the validated
        // IOptions<OpenEhrStorageOptions>; invalid storage settings fail the host build here.
        var storage = new OpenEhrStorageOptions();
        new OpenEhrStorageOptionsSetup(configuration).Configure(storage);
        if (storage.SqlServer is { } sqlServer)
        {
            RegisterSqlServer(builder, sqlServer);
        }
        else
        {
            builder.RegisterModule<InMemoryDataLayerModule>();

            builder.RegisterType<FhirConnectBootstrapService>().As<IHostedService>().SingleInstance();

            // After bootstrap; its loops wait for ApplicationStarted anyway.
            builder.RegisterType<FhirSyncHostedService>().As<IHostedService>().SingleInstance();
        }
    }

    // One store instance serves every storage port it implements, as the in-memory module does. The settings instance is
    // registered too: it is the one the store and executor are built from.
    private static void RegisterSqlServer(ContainerBuilder builder, OpenEhrSqlServerStorageOptions sqlServer)
    {
        builder.RegisterInstance(sqlServer);
        builder.Register(context => new SqlTemplateAuthority(
                sqlServer.ConnectionString,
                BootstrapFhirConnectHandler.PendingOwnerPrefix,
                BootstrapFhirConnectHandler.ProtectionOwner,
                context.Resolve<IHostApplicationLifetime>().ApplicationStopping,
                sqlServer.Lease))
            .SingleInstance();
        builder.Register(context =>
            {
                var logger = context.Resolve<ILogger<SqlAuthorityService>>();
                return new SqlServerOpenEhrStore(
                    context.Resolve<SqlTemplateAuthority>(),
                    () => PendingReleaseFailed(logger),
                    context.Resolve<ISourceKeyDigester>(),
                    context.Resolve<TimeProvider>());
            })
            .AsSelf()
            .AsImplementedInterfaces()
            .SingleInstance();
        builder.Register(_ => new SqlServerAqlExecutor(sqlServer.ConnectionStringFor, sqlServer.Aql))
            .As<IAqlExecutor>()
            .SingleInstance();

        if (sqlServer.ApplySchemaOnStartup)
        {
            builder.RegisterInstance<SchemaDeployment>(SchemaDeployer.DeployAsync);
            builder.RegisterType<SqlServerSchemaDeploymentService>().As<IHostedService>().SingleInstance();
        }

        builder.RegisterInstance<SqlSchemaProbe>(cancellationToken => SchemaProbe.ProbeAsync(sqlServer.ConnectionString, cancellationToken));
        builder.RegisterType<SqlServerRcsiDiagnosticService>().As<IHostedService>().SingleInstance();
        builder.RegisterType<FhirConnectBootstrapService>().AsSelf().SingleInstance();
        builder.RegisterType<FhirSyncHostedService>().AsSelf().SingleInstance();
        builder.RegisterType<SqlAuthorityService>().AsSelf().As<IHostedService>().SingleInstance();
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "SQL pending template release failed; protection will be retained until cleanup succeeds.")]
    private static partial void PendingReleaseFailed(ILogger logger);

    // SQL-only lifecycle: optional schema deployment remains opt-in deploy-or-fail in StartingAsync. Only the
    // coordinator starts automatically; bootstrap and sync run behind it and are not ordinary hosted SQL services.
    // After ApplicationStarted it first probes the schema ledger (read-only; the host never deploys by default) and
    // takes no authority, and runs no bootstrap or sync, until the ledger records the required version.
    internal sealed partial class SqlAuthorityService(
        SqlTemplateAuthority authority,
        SqlServerOpenEhrStore store,
        SqlSchemaProbe schemaProbe,
        IOptions<OpenEhrTenancyOptions> tenancy,
        ITenantRegistry tenants,
        FhirIntegrationSettings integration,
        FhirConnectBootstrapService bootstrap,
        FhirSyncHostedService sync,
        IHostApplicationLifetime lifetime,
        ILogger<SqlAuthorityService> logger) : BackgroundService
    {
        private const string GenericNotReady = "SQL storage is not ready.";
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan AttemptDeadline = TimeSpan.FromSeconds(5);
        private readonly Lock _admissionGate = new();
        private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _ready;
        private bool _closing;
        private int _admitted;
        private int _lossShutdownStarted;
        private int _recoveryLogPending;
        private volatile string _notReadyReason = GenericNotReady;

        /// <summary>
        /// The fixed text <c>/health/ready</c> returns while the host is not admitting requests. It is chosen from the
        /// last schema probe and cached, so no health request does SQL I/O, and it never carries server error text.
        /// </summary>
        internal string NotReadyReason => _notReadyReason;

        internal bool TryAdmit()
        {
            lock (_admissionGate)
            {
                if (!_ready || _closing || !authority.IsHeld)
                {
                    return false;
                }

                _admitted++;
                return true;
            }
        }

        internal void EndRequest()
        {
            lock (_admissionGate)
            {
                _admitted--;
                if (_closing && _admitted == 0)
                {
                    _drained.TrySetResult();
                }
            }
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            CloseAdmission();
            await base.StopAsync(cancellationToken);
            if (ExecuteTask is not { IsCompletedSuccessfully: true } || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await _drained.Task.WaitAsync(cancellationToken);
                // IsHeld includes ApplicationStopping; the release verifies the underlying lease instead.
                await authority.TryReleaseDrainedAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is SqlException or InvalidOperationException or OperationCanceledException or TimeoutException)
            {
                ReportSafely(ReleaseUnconfirmed);
            }
        }

        [SuppressMessage("Reliability", "CA2025:Ensure tasks using IDisposable instances complete before the instances are disposed",
            Justification = "The finally joins both cancellation observers with Task.WhenAll before disposing their shared source.")]
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var running = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
            CancellationToken cancellationToken = running.Token;
            Task monitor = Task.CompletedTask;
            Task expiry = Task.CompletedTask;
            Task stopOnLoss = Task.CompletedTask;
            bool syncStarted = false;
            try
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using CancellationTokenRegistration onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
                await started.Task.WaitAsync(cancellationToken);

                await AwaitCompatibleSchemaAsync(cancellationToken);
                await AcquireAsync(cancellationToken);
                stopOnLoss = StopOnLossAsync(running);
                monitor = MonitorAsync(running);
                expiry = WatchExpiryAsync(cancellationToken);
                var served = tenancy.Value.Tenants
                    .Where(tenant => tenants.IsKnown(tenant.TenantId))
                    .Select(tenant => new TenantId(tenant.TenantId))
                    .ToDictionary(tenant => tenant, tenant => integration.TryGetTenant(tenant, out _));
                await ReconcileAsync(served, cancellationToken);

                // There is no authority gate around user/bootstrap callbacks.
                await bootstrap.StartingAsync(cancellationToken);
                await authority.CheckAsync(cancellationToken);
                if (authority.IsHeld)
                {
                    lock (_admissionGate)
                    {
                        _ready = !_closing;
                    }

                    await sync.StartWithAuthorityAsync(authority, cancellationToken);
                    syncStarted = true;
                }

                // The observer stops this incarnation; monitoring never goes back to acquisition.
                await await Task.WhenAny(monitor, stopOnLoss);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Normal host shutdown, including shutdown requested by the loss observer.
            }
            catch (Exception)
            {
                StopWithDiagnostic(InitializationFailed);
            }
            finally
            {
                CloseAdmission();
                try
                {
                    await Task.WhenAll(running.CancelAsync(), monitor, expiry, stopOnLoss);
                    if (syncStarted)
                    {
                        await sync.StopAsync(CancellationToken.None);
                    }
                }
                finally
                {
                    // The loss observer can request local cancellation, so join it before disposing the source.
                    running.Dispose();
                }
                // The container disposes the physical session after hosted services, including HTTP, have stopped.
            }
        }

        private void CloseAdmission()
        {
            lock (_admissionGate)
            {
                _closing = true;
                _ready = false;
                if (_admitted == 0)
                {
                    _drained.TrySetResult();
                }
            }
        }

        // Probes until the ledger records the required version. Each attempt is bounded like an acquisition attempt, and
        // the state is logged and cached only when it changes, so a long wait neither floods the log nor reads SQL per
        // health request. A compatible ledger is probed once: the host does not re-check per request or on a timer.
        private async Task AwaitCompatibleSchemaAsync(CancellationToken cancellationToken)
        {
            SchemaProbeStatus? reported = null;
            while (true)
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(AttemptDeadline);
                SchemaProbeResult result;
                try
                {
                    result = await schemaProbe(attempt.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    result = new SchemaProbeResult(SchemaProbeStatus.Unavailable, SchemaDeployer.LatestVersion, null);
                }

                if (result.Status == SchemaProbeStatus.Compatible)
                {
                    if (result.IsNewer)
                    {
                        SchemaNewer(logger, result.LedgerVersion ?? 0, result.RequiredVersion);
                    }

                    _notReadyReason = GenericNotReady;
                    return;
                }

                _notReadyReason = ReasonFor(result.Status);
                if (reported != result.Status)
                {
                    ReportSchema(result);
                    reported = result.Status;
                }

                await Task.Delay(PollInterval, cancellationToken);
            }
        }

        private void ReportSchema(SchemaProbeResult result)
        {
            switch (result.Status)
            {
                case SchemaProbeStatus.LedgerMissing:
                    SchemaLedgerMissing(logger);
                    break;
                case SchemaProbeStatus.LedgerEmpty:
                    SchemaLedgerEmpty(logger);
                    break;
                case SchemaProbeStatus.LedgerTooOld:
                    SchemaTooOld(logger, result.LedgerVersion ?? 0, result.RequiredVersion);
                    break;
                case SchemaProbeStatus.LedgerLacksRequiredVersion:
                    SchemaLacksRequired(logger, result.LedgerVersion ?? 0, result.RequiredVersion);
                    break;
                case SchemaProbeStatus.Unreadable:
                    SchemaUnreadable(logger);
                    break;
                default:
                    SchemaUnavailable(logger);
                    break;
            }
        }

        private static string ReasonFor(SchemaProbeStatus status) => status switch
        {
            SchemaProbeStatus.LedgerMissing => "SQL storage is not ready: the schema ledger dbo.SchemaVersion does not exist.",
            SchemaProbeStatus.LedgerEmpty => "SQL storage is not ready: the schema ledger dbo.SchemaVersion is empty.",
            SchemaProbeStatus.LedgerTooOld => "SQL storage is not ready: the schema is older than this server requires.",
            SchemaProbeStatus.LedgerLacksRequiredVersion =>
                "SQL storage is not ready: the schema ledger dbo.SchemaVersion does not record the version this server requires.",
            SchemaProbeStatus.Unreadable =>
                "SQL storage is not ready: the schema ledger dbo.SchemaVersion cannot be read; the runtime login needs SELECT on it.",
            _ => "SQL storage is not ready: the database is unreachable.",
        };

        private async Task AcquireAsync(CancellationToken cancellationToken)
        {
            bool? contention = null;
            while (true)
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(AttemptDeadline);
                bool blocked;
                try
                {
                    if (await authority.TryAcquireAsync(attempt.Token))
                    {
                        return;
                    }

                    blocked = true;
                }
                catch (Exception exception) when (IsAttemptFailure(exception, cancellationToken))
                {
                    blocked = false;
                }

                if (contention != blocked)
                {
                    if (blocked)
                    {
                        AuthorityHeld(logger);
                    }
                    else
                    {
                        AuthorityUnavailable(logger);
                    }

                    contention = blocked;
                }

                await Task.Delay(PollInterval, cancellationToken);
            }
        }

        private async Task ReconcileAsync(IReadOnlyDictionary<TenantId, bool> served, CancellationToken cancellationToken)
        {
            bool reported = false;
            while (true)
            {
                try
                {
                    await store.ReconcileTemplateProtectionAsync(served, cancellationToken);
                    return;
                }
                catch (Exception exception) when (SqlTemplateAuthority.IsVerificationContention(exception)
                    && authority.IsHeld && !cancellationToken.IsCancellationRequested)
                {
                    // Yield the owning session to renewal while an existing tenant writer finishes.
                    if (!reported)
                    {
                        ReconciliationUnavailable(logger);
                        reported = true;
                    }

                    await Task.Delay(PollInterval, cancellationToken);
                }
            }
        }

        private async Task MonitorAsync(CancellationTokenSource running)
        {
            CancellationToken cancellationToken = running.Token;
            try
            {
                using var timer = new PeriodicTimer(authority.RenewalInterval);
                while (await timer.WaitForNextTickAsync(cancellationToken))
                {
                    await authority.RenewAsync(cancellationToken);
                    ReportRecovery();

                    if (authority.IsHeld)
                    {
                        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        attempt.CancelAfter(authority.RenewalInterval);
                        await store.RetryPendingTemplateReleaseAsync(attempt.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                authority.FenceAfterMonitorFailure(exception);
                await StopForLossAsync(running);
            }
        }

        private void ReportRecovery()
        {
            if (Interlocked.Exchange(ref _recoveryLogPending, 1) != 0)
            {
                return;
            }

            if (!authority.IsHeld || authority.TakeRecoveryDiagnostic() is not { } recovery)
            {
                Volatile.Write(ref _recoveryLogPending, 0);
                return;
            }

            _ = Task.Run(() =>
            {
                try
                {
                    if (authority.IsHeld)
                    {
                        ReportSafely(log => AuthorityRecovered(
                            log, recovery.Reason, recovery.Stage, recovery.SqlErrors, recovery.RenewalAge.TotalMilliseconds, recovery.Attempts));
                    }
                }
                finally
                {
                    Volatile.Write(ref _recoveryLogPending, 0);
                }
            });
        }

        private async Task WatchExpiryAsync(CancellationToken cancellationToken)
        {
            try
            {
                await authority.WatchExpiryAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }

        private async Task StopOnLossAsync(CancellationTokenSource running)
        {
            CancellationToken cancellationToken = running.Token;
            try
            {
                await authority.Lost.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await StopForLossAsync(running);
        }

        private async Task StopForLossAsync(CancellationTokenSource running)
        {
            if (Interlocked.Exchange(ref _lossShutdownStarted, 1) != 0)
            {
                return;
            }

            CloseAdmission();
            // Cancel SQL sync through its local linked token even if a host-stopping callback blocks.
            Task canceled = running.CancelAsync();
            // A synchronous sink may block indefinitely. Don't await it during loss handling or shutdown.
            var diagnostic = authority.LossDiagnostic;
            _ = Task.Run(() => ReportSafely(log => AuthorityLost(
                log, diagnostic?.Reason ?? "monitor-failed", diagnostic?.Stage ?? "renew", diagnostic?.ProbeStage ?? "none",
                diagnostic?.SqlErrors ?? string.Empty, diagnostic?.RenewalAge.TotalMilliseconds, diagnostic?.Attempts ?? 0)));
            lifetime.StopApplication();
            await canceled;
        }

        private void StopWithDiagnostic(Action<ILogger> report)
        {
            ReportSafely(report);
            lifetime.StopApplication();
        }

        private void ReportSafely(Action<ILogger> report)
        {
            try
            {
                report(logger);
            }
            catch (Exception)
            {
                // A failed log sink must not stop the fail-closed notification.
            }
        }

        private static bool IsAttemptFailure(Exception exception, CancellationToken cancellationToken) =>
            !cancellationToken.IsCancellationRequested
            && exception is SqlException or InvalidOperationException or OperationCanceledException or TimeoutException;

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL template authority held by another instance.")]
        private static partial void AuthorityHeld(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL schema probe could not reach the database; it will retry.")]
        private static partial void SchemaUnavailable(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "SQL schema ledger dbo.SchemaVersion does not exist; deploy the schema out of band; the probe will retry.")]
        private static partial void SchemaLedgerMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "SQL schema ledger dbo.SchemaVersion is empty; deploy the schema out of band; the probe will retry.")]
        private static partial void SchemaLedgerEmpty(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "SQL schema is at version {LedgerVersion}, older than the required version {RequiredVersion}; upgrade it out of band; the probe will retry.")]
        private static partial void SchemaTooOld(ILogger logger, int ledgerVersion, int requiredVersion);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "SQL schema ledger dbo.SchemaVersion is at version {LedgerVersion} but does not record the required version {RequiredVersion}; reconcile the schema out of band; the probe will retry.")]
        private static partial void SchemaLacksRequired(ILogger logger, int ledgerVersion, int requiredVersion);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "SQL schema ledger dbo.SchemaVersion cannot be read; grant the runtime login SELECT on it; the probe will retry.")]
        private static partial void SchemaUnreadable(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "SQL schema is at version {LedgerVersion}, newer than the required version {RequiredVersion}; it is accepted because the required version is present.")]
        private static partial void SchemaNewer(ILogger logger, int ledgerVersion, int requiredVersion);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL template authority is unavailable; acquisition will retry.")]
        private static partial void AuthorityUnavailable(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL template protection reconciliation is unavailable; it will retry.")]
        private static partial void ReconciliationUnavailable(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "SQL template authority was lost; admission is closed and the host is stopping. Reason={Reason} Stage={Stage} ProbeStage={ProbeStage} SqlErrors={SqlErrors} RenewalAgeMs={RenewalAgeMs} Attempts={Attempts}.")]
        private static partial void AuthorityLost(
            ILogger logger, string reason, string stage, string probeStage, string sqlErrors, double? renewalAgeMs, int attempts);

        [LoggerMessage(Level = LogLevel.Information, Message = "SQL template authority verification recovered. Reason={Reason} Stage={Stage} SqlErrors={SqlErrors} RenewalAgeMs={RenewalAgeMs} Attempts={Attempts}.")]
        private static partial void AuthorityRecovered(ILogger logger, string reason, string stage, string sqlErrors, double renewalAgeMs, int attempts);

        [LoggerMessage(Level = LogLevel.Error, Message = "SQL template authority initialization failed; the host is stopping.")]
        private static partial void InitializationFailed(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL template authority release was not confirmed after drain.")]
        private static partial void ReleaseUnconfirmed(ILogger logger);
    }
}
