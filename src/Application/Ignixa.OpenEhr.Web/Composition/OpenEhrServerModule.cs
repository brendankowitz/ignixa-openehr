// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Composes the server behind the Api: the Application layer with the bound <see cref="OpenEhrApplicationOptions"/>,
/// <see cref="FhirIntegrationOptions"/> and <see cref="FhirSyncOptions"/>, and the data layer chosen by <c>OpenEhr:Storage:Provider</c>. This is the one
/// place a storage provider is selected and registered. Pair it with
/// <see cref="OpenEhrServerServiceCollectionExtensions.AddOpenEhrServer"/>.
/// </summary>
internal sealed class OpenEhrServerModule(IConfiguration configuration) : Module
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
        }

        // After the schema deployment: the bootstrap provisions templates into the store. The host runs the lifecycle
        // services' StartingAsync in registration order, one after another, because AddOpenEhrServer forces
        // HostOptions.ServicesStartConcurrently to false; registration order alone is not a dependency.
        builder.RegisterType<FhirConnectBootstrapService>().As<IHostedService>().SingleInstance();

        // After the bootstrap; its loops wait for ApplicationStarted anyway, so the first run finds every engine installed.
        builder.RegisterType<FhirSyncHostedService>().As<IHostedService>().SingleInstance();
    }

    // One store instance serves every storage port it implements, as the in-memory module does. The settings instance is
    // registered too: it is the one the store and executor are built from.
    private static void RegisterSqlServer(ContainerBuilder builder, OpenEhrSqlServerStorageOptions sqlServer)
    {
        builder.RegisterInstance(sqlServer);
        builder.Register(_ => new SqlServerOpenEhrStore(sqlServer.ConnectionStringFor))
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

        builder.RegisterType<SqlServerRcsiDiagnosticService>().As<IHostedService>().SingleInstance();
    }
}
