// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain;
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

        // Likewise for the FHIR integration: the module snapshots these options into FhirIntegrationSettings while the
        // container is built, so a malformed OpenEhr:FhirIntegration section fails the host build.
        builder.Register(context => context.Resolve<IOptions<FhirIntegrationOptions>>().Value)
            .As<FhirIntegrationOptions>()
            .SingleInstance();

        // And for the FHIR sync job, whose options the module snapshots into FhirSyncSettings over the integration's.
        builder.Register(context => context.Resolve<IOptions<FhirSyncOptions>>().Value)
            .As<FhirSyncOptions>()
            .SingleInstance();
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
                context.Resolve<IHostApplicationLifetime>().ApplicationStopping))
            .SingleInstance();
        builder.Register(context =>
            {
                var logger = context.Resolve<ILogger<SqlAuthorityService>>();
                return new SqlServerOpenEhrStore(context.Resolve<SqlTemplateAuthority>(), () => PendingReleaseFailed(logger));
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
    internal sealed partial class SqlAuthorityService(
        SqlTemplateAuthority authority,
        SqlServerOpenEhrStore store,
        IOptions<OpenEhrTenancyOptions> tenancy,
        ITenantRegistry tenants,
        FhirIntegrationSettings integration,
        FhirConnectBootstrapService bootstrap,
        FhirSyncHostedService sync,
        IHostApplicationLifetime lifetime,
        ILogger<SqlAuthorityService> logger) : BackgroundService
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan AttemptDeadline = TimeSpan.FromSeconds(5);
        private int _ready;

        internal bool IsReady => Volatile.Read(ref _ready) != 0 && authority.IsHeld;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var running = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
            CancellationToken cancellationToken = running.Token;
            Task monitor = Task.CompletedTask;
            Task stopOnLoss = Task.CompletedTask;
            bool syncStarted = false;
            try
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using CancellationTokenRegistration onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
                await started.Task.WaitAsync(cancellationToken);

                await AcquireAsync(cancellationToken);
                stopOnLoss = StopOnLossAsync(cancellationToken);
                monitor = MonitorAsync(cancellationToken);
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
                    Volatile.Write(ref _ready, 1);
                    await sync.StartAsync(cancellationToken);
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
                Volatile.Write(ref _ready, 0);
                await running.CancelAsync();
                await Task.WhenAll(monitor, stopOnLoss);
                if (syncStarted)
                {
                    await sync.StopAsync(CancellationToken.None);
                }
                // The container disposes the physical session after hosted services, including HTTP, have stopped.
            }
        }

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
                catch (SqlException) when (authority.IsHeld && !cancellationToken.IsCancellationRequested)
                {
                    // For example, an out-of-band deployment has not applied the schema yet. No reload is admitted.
                    if (!reported)
                    {
                        ReconciliationUnavailable(logger);
                        reported = true;
                    }

                    await Task.Delay(PollInterval, cancellationToken);
                }
            }
        }

        private async Task MonitorAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (true)
                {
                    await Task.Delay(PollInterval, cancellationToken);
                    await authority.CheckAsync(cancellationToken);
                    if (authority.IsHeld)
                    {
                        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        attempt.CancelAfter(AttemptDeadline);
                        await store.RetryPendingTemplateReleaseAsync(attempt.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                StopWithDiagnostic(AuthorityLost);
            }
        }

        private async Task StopOnLossAsync(CancellationToken cancellationToken)
        {
            try
            {
                await authority.Lost.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            StopWithDiagnostic(AuthorityLost);
        }

        private void StopWithDiagnostic(Action<ILogger> report)
        {
            try
            {
                report(logger);
            }
            catch (Exception)
            {
                // A failed log sink must not stop the fail-closed notification.
            }
            finally
            {
                lifetime.StopApplication();
            }
        }

        private static bool IsAttemptFailure(Exception exception, CancellationToken cancellationToken) =>
            !cancellationToken.IsCancellationRequested
            && exception is SqlException or InvalidOperationException or OperationCanceledException or TimeoutException;

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL template authority held by another instance.")]
        private static partial void AuthorityHeld(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL template authority is unavailable; acquisition will retry.")]
        private static partial void AuthorityUnavailable(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL template protection reconciliation is unavailable; it will retry.")]
        private static partial void ReconciliationUnavailable(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "SQL template authority was lost; admission is closed and the host is stopping.")]
        private static partial void AuthorityLost(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "SQL template authority initialization failed; the host is stopping.")]
        private static partial void InitializationFailed(ILogger logger);
    }
}
