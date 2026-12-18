// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Autofac;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Tests;

public sealed class OpenEhrApplicationModuleTests
{
    public static TheoryData<Type> HandlerInterfaces()
    {
        TheoryData<Type> data = [];
        foreach (Type handlerInterface in typeof(OpenEhrApplicationModule).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)))
        {
            data.Add(handlerInterface);
        }

        return data;
    }

    [Fact]
    public void GivenApplicationAssembly_WhenListingHandlers_ThenEveryRequestHasOne()
    {
        Type[] requests = typeof(OpenEhrApplicationModule).Assembly.GetTypes()
            .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>)))
            .ToArray();

        requests.Length.ShouldBe(42);
                HandlerInterfaces().Count.ShouldBe(42);
    }

    [Theory]
    [MemberData(nameof(HandlerInterfaces))]
    public void GivenModules_WhenResolvingAHandler_ThenItResolves(Type handlerInterface)
    {
        using IContainer container = BuildContainer();

        container.Resolve(handlerInterface).ShouldNotBeNull();
    }

    [Fact]
    public void GivenModules_WhenResolvingTheTemplateCatalog_ThenOneInstanceIsShared()
    {
        using IContainer container = BuildContainer();

        container.Resolve<TemplateCatalog>().ShouldBeSameAs(container.Resolve<TemplateCatalog>());
    }

    [Fact]
    public void GivenModules_WhenResolvingTheGuardrailAndUploadOptions_ThenOneInstanceOfEachWithItsDefaultsIsShared()
    {
        using IContainer container = BuildContainer();

        AqlGuardrailOptions guardrails = container.Resolve<AqlGuardrailOptions>();
        TemplateUploadOptions upload = container.Resolve<TemplateUploadOptions>();

        guardrails.ShouldBeSameAs(container.Resolve<AqlGuardrailOptions>());
        upload.ShouldBeSameAs(container.Resolve<TemplateUploadOptions>());
        (guardrails.DefaultFetch, guardrails.MaxFetch, guardrails.MaxLimit).ShouldBe((null, null, null));
        upload.Reupload.ShouldBe(TemplateReuploadPolicy.ReplaceUnreferenced);
    }

    [Fact]
    public async Task GivenTheHostsOwnUploadOptions_WhenATakenTemplateIdIsUploadedAgain_ThenTheHostsPolicyApplies()
    {
        using IContainer container = BuilderWith(new TemplateUploadOptions { Reupload = TemplateReuploadPolicy.Reject }).Build();
        IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>> upload =
            container.Resolve<IRequestHandler<UploadTemplateCommand, OpenEhrResult<TemplateView>>>();
        string opt = DataLayer.TestSupport.OpenEhrTestRm.TemplateOptXml();
        (await upload.HandleAsync(new UploadTemplateCommand(new TenantId(1), opt), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        OpenEhrResult<TemplateView> again = await upload.HandleAsync(new UploadTemplateCommand(new TenantId(1), opt), CancellationToken.None);

        again.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists("A template with this template id already exists in the tenant."));
    }

    [Fact]
    public void GivenModules_WhenResolvingTheCodeMembershipRegistry_ThenOneEmptyInstanceIsShared()
    {
        using IContainer container = BuildContainer();

        ITenantCodeMembershipRegistry registry = container.Resolve<ITenantCodeMembershipRegistry>();

        registry.ShouldBeSameAs(container.Resolve<ITenantCodeMembershipRegistry>());
        registry.TryGet(new TenantId(1), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenModules_WhenResolvingTheFhirConnectServices_ThenOneRegistryAndOneTransformerOverItAreShared()
    {
        using IContainer container = BuildContainer();

        FhirConnectEngineRegistry registry = container.Resolve<FhirConnectEngineRegistry>();
        IFhirToOpenEhrTransformer transformer = container.Resolve<IFhirToOpenEhrTransformer>();

        registry.ShouldBeSameAs(container.Resolve<FhirConnectEngineRegistry>());
        transformer.ShouldBeOfType<FhirConnectToOpenEhrTransformer>().ShouldBeSameAs(container.Resolve<IFhirToOpenEhrTransformer>());
        registry.TryGet(new TenantId(1), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenModules_WhenResolvingTheFhirSourceCommitter_ThenEachResolutionIsANewInstance()
    {
        using IContainer container = BuildContainer();

        FhirSourceCommitter committer = container.Resolve<FhirSourceCommitter>();

        committer.ShouldNotBeSameAs(container.Resolve<FhirSourceCommitter>());
    }

    [Fact]
    public void GivenModules_WhenResolvingTheFhirSyncSettings_ThenOneSnapshotOfTheDefaultsIsSharedAndSyncsNoTenant()
    {
        using IContainer container = BuildContainer();

        FhirSyncSettings settings = container.Resolve<FhirSyncSettings>();

        settings.ShouldBeSameAs(container.Resolve<FhirSyncSettings>());
        settings.Tenants.ShouldBeEmpty();
    }

    [Fact]
    public void GivenModules_WhenResolvingTheFhirSyncMetrics_ThenOneInstanceOnTheSyncMeterIsShared()
    {
        using IContainer container = BuildContainer();

        FhirSyncMetrics metrics = container.Resolve<FhirSyncMetrics>();

        metrics.ShouldBeSameAs(container.Resolve<FhirSyncMetrics>());
        metrics.Meter.Name.ShouldBe("Ignixa.OpenEhr.FhirSync");
    }

    [Fact]
    public void GivenModules_WhenResolvingTheFhirSourceClient_ThenOneHttpClientIsShared()
    {
        using IContainer container = BuildContainer();

        IFhirSourceClient client = container.Resolve<IFhirSourceClient>();

        client.ShouldBeOfType<HttpFhirSourceClient>().ShouldBeSameAs(container.Resolve<IFhirSourceClient>());
    }

    [Fact]
    public void GivenInvalidFhirSyncOptions_WhenBuildingTheContainer_ThenBuildThrowsListingTheFailure()
    {
        var sync = new FhirSyncOptions();
        sync.Tenants.Add(new FhirSyncTenantOptions { TenantId = 3 });
        var builder = new ContainerBuilder();
        builder.RegisterInstance(sync);
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        Exception thrown = Should.Throw<Exception>(() => builder.Build());

        InvalidOperationException invalid = Innermost<InvalidOperationException>(thrown);
        invalid.Message.ShouldStartWith("The FHIR sync options are invalid:");
        invalid.Message.ShouldContain("Tenants[0].TenantId: the tenant is not served by the FHIR integration");
    }

    [Fact]
    public void GivenTheHostsOwnCodeMembershipRegistryRegisteredBeforeTheModule_WhenResolving_ThenItIsKept()
    {
        var hostRegistry = new TenantCodeMembershipRegistry();
        var builder = new ContainerBuilder();
        builder.RegisterInstance(hostRegistry).As<ITenantCodeMembershipRegistry>();
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        using IContainer container = builder.Build();

        container.Resolve<ITenantCodeMembershipRegistry>().ShouldBeSameAs(hostRegistry);
    }

    [Fact]
    public async Task GivenModules_WhenRunningResolvedHandlers_ThenTheyShareTheStore()
    {
        using IContainer container = BuildContainer();
        var tenant = new TenantId(1);

        EhrView created = (await container.Resolve<IRequestHandler<CreateEhrCommand, OpenEhrResult<EhrView>>>()
            .HandleAsync(new CreateEhrCommand(tenant, null, AuditInput.Empty), CancellationToken.None)).Value;
        OpenEhrResult<EhrView> read = await container.Resolve<IRequestHandler<GetEhrQuery, OpenEhrResult<EhrView>>>()
            .HandleAsync(new GetEhrQuery(tenant, created.EhrId), CancellationToken.None);

        read.Value.EhrId.ShouldBe(created.EhrId);
        read.Value.SystemId.ShouldBe("ignixa-openehr");
    }

    [Fact]
    public void GivenRegisteredOptionsAndClock_WhenBuilding_ThenTheyAreKept()
    {
        var options = new OpenEhrApplicationOptions { DefaultSystemId = "configured" };
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var builder = new ContainerBuilder();
        builder.RegisterInstance(options);
        builder.RegisterInstance(clock).As<TimeProvider>();
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        using IContainer container = builder.Build();

        container.Resolve<OpenEhrApplicationOptions>().ShouldBeSameAs(options);
        container.Resolve<TimeProvider>().ShouldBeSameAs(clock);
        container.Resolve<ISystemIdProvider>().GetSystemId(new TenantId(3)).ShouldBe("configured");
    }

    [Fact]
    public void GivenAnInvalidDefaultSystemId_WhenBuildingTheContainer_ThenBuildThrowsBeforeAnyHandlerIsResolved()
    {
        ContainerBuilder builder = BuilderWith(new OpenEhrApplicationOptions { DefaultSystemId = "not a uid" });

        ArgumentException invalid = InnermostArgumentException(Should.Throw<Exception>(() => builder.Build()));

        invalid.Message.ShouldContain(nameof(OpenEhrApplicationOptions.DefaultSystemId));
    }

    [Fact]
    public void GivenAnInvalidTenantSystemId_WhenBuildingTheContainer_ThenBuildThrowsBeforeAnyHandlerIsResolved()
    {
        var options = new OpenEhrApplicationOptions();
        options.TenantSystemIds[3] = "tenant::with-extension";
        ContainerBuilder builder = BuilderWith(options);

        ArgumentException invalid = InnermostArgumentException(Should.Throw<Exception>(() => builder.Build()));

        invalid.Message.ShouldContain("TenantSystemIds[3]");
    }

    [Fact]
    public void GivenTheHostsOwnSystemIdProviderRegisteredBeforeTheModule_WhenBuildingWithInvalidOptions_ThenBuildSucceedsWithTheHostProvider()
    {
        var hostProvider = new FixedSystemIdProvider();
        var builder = new ContainerBuilder();
        builder.RegisterInstance(new OpenEhrApplicationOptions { DefaultSystemId = "not a uid" });
        builder.RegisterInstance(hostProvider).As<ISystemIdProvider>();
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        using IContainer container = builder.Build();

        container.Resolve<ISystemIdProvider>().ShouldBeSameAs(hostProvider);
    }

    // A later registration wins in Autofac, so the configured provider is registered but never selected: it must not be
    // built, or its unused invalid options would abort Build().
    [Fact]
    public void GivenTheHostsOwnSystemIdProviderRegisteredAfterTheModule_WhenBuildingWithInvalidOptions_ThenBuildSucceedsWithTheHostProvider()
    {
        var hostProvider = new FixedSystemIdProvider();
        var builder = new ContainerBuilder();
        builder.RegisterInstance(new OpenEhrApplicationOptions { DefaultSystemId = "not a uid" });
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        builder.RegisterInstance(hostProvider).As<ISystemIdProvider>();

        using IContainer container = builder.Build();

        container.Resolve<ISystemIdProvider>().ShouldBeSameAs(hostProvider);
    }

    [Fact]
    public void GivenADefaultFetchAboveTheMaximumFetch_WhenBuildingTheContainer_ThenBuildThrowsNamingBothOptions()
    {
        // The setters validate each value on its own; only the pair is checked when the container is built.
        ContainerBuilder builder = BuilderWith(new AqlGuardrailOptions { DefaultFetch = 11, MaxFetch = 10 });

        InvalidOperationException invalid = Innermost<InvalidOperationException>(Should.Throw<Exception>(() => builder.Build()));

        invalid.Message.ShouldContain(nameof(AqlGuardrailOptions.DefaultFetch));
        invalid.Message.ShouldContain(nameof(AqlGuardrailOptions.MaxFetch));
    }

    [Fact]
    public async Task GivenGuardrailOptions_WhenResolvingTheAdHocHandler_ThenTheGuardrailsApply()
    {
        using IContainer container = BuilderWith(new AqlGuardrailOptions { MaxFetch = 10 }).Build();

        OpenEhrResult<AqlResultSet> result = await container.Resolve<IRequestHandler<ExecuteAqlQuery, OpenEhrResult<AqlResultSet>>>()
            .HandleAsync(
                new ExecuteAqlQuery(new TenantId(1), "SELECT e/ehr_id/value FROM EHR e", new Dictionary<string, object?>(), null, 11, null),
                CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["fetch exceeds this server's maximum of 10."]);
    }

    [Fact]
    public void GivenModules_WhenResolvingTheGuardrails_ThenOneInstanceIsShared()
    {
        using IContainer container = BuildContainer();

        container.Resolve<AqlGuardrails>().ShouldBeSameAs(container.Resolve<AqlGuardrails>());
    }

    [Fact]
    public async Task GivenModules_WhenTheResolvedDirectoryHandlersRun_ThenTheDefaultBoundsAreSharedAndTheInMemoryStoreKeepsTheDirectory()
    {
        using IContainer container = BuildContainer();
        var tenant = new TenantId(1);
        DirectoryGuardrailOptions bounds = container.Resolve<DirectoryGuardrailOptions>();
        EhrView ehr = (await container.Resolve<IRequestHandler<CreateEhrCommand, OpenEhrResult<EhrView>>>()
            .HandleAsync(new CreateEhrCommand(tenant, null, AuditInput.Empty), CancellationToken.None)).Value;

        OpenEhrResult<VersionView> created = await container.Resolve<IRequestHandler<CreateDirectoryCommand, OpenEhrResult<VersionView>>>()
            .HandleAsync(new CreateDirectoryCommand(tenant, ehr.EhrId, DataLayer.TestSupport.OpenEhrTestRm.Folder(), AuditInput.Empty), CancellationToken.None);
        OpenEhrResult<DirectoryView> read = await container.Resolve<IRequestHandler<GetDirectoryQuery, OpenEhrResult<DirectoryView>>>()
            .HandleAsync(new GetDirectoryQuery(tenant, ehr.EhrId, null, null, "episodes"), CancellationToken.None);

        bounds.ShouldBeSameAs(container.Resolve<DirectoryGuardrailOptions>());
        (bounds.MaxDepth, bounds.MaxItemsPerFolder, bounds.MaxFolders).ShouldBe((32, 1000, 1000));
        read.Value.Version.Uid.Value.ShouldBe(created.Value.Uid.Value);
        read.Value.Folder!.Name!.Value.ShouldBe("episodes");
    }

    [Fact]
    public async Task GivenTheHostsOwnDirectoryBounds_WhenADirectoryOverThemIsCreated_ThenTheHostsBoundsApply()
    {
        using IContainer container = BuilderWith(new DirectoryGuardrailOptions { MaxFolders = 1 }).Build();
        var tenant = new TenantId(1);
        EhrView ehr = (await container.Resolve<IRequestHandler<CreateEhrCommand, OpenEhrResult<EhrView>>>()
            .HandleAsync(new CreateEhrCommand(tenant, null, AuditInput.Empty), CancellationToken.None)).Value;

        OpenEhrResult<VersionView> created = await container.Resolve<IRequestHandler<CreateDirectoryCommand, OpenEhrResult<VersionView>>>()
            .HandleAsync(new CreateDirectoryCommand(tenant, ehr.EhrId, DataLayer.TestSupport.OpenEhrTestRm.Folder(), AuditInput.Empty), CancellationToken.None);

        created.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["/: The directory holds more than 1 folders."]);
    }

    // Registers the host's own options instance (of any options type the module registers only if the host did not).
    private static ContainerBuilder BuilderWith<TOptions>(TOptions options)
        where TOptions : class
    {
        var builder = new ContainerBuilder();
        builder.RegisterInstance(options);
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        return builder;
    }

    // Autofac wraps an activation failure; the provider's own ArgumentException is the innermost one.
    private static ArgumentException InnermostArgumentException(Exception exception)
    {
        ArgumentException? found = null;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            found = current as ArgumentException ?? found;
        }

        return found.ShouldNotBeNull();
    }

    private static TException Innermost<TException>(Exception exception)
        where TException : Exception
    {
        TException? found = null;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            found = current as TException ?? found;
        }

        return found.ShouldNotBeNull();
    }

    private static IContainer BuildContainer()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        return builder.Build();
    }

    private sealed class FixedSystemIdProvider : ISystemIdProvider
    {
        public string GetSystemId(TenantId tenantId) => "host-system";
    }
}