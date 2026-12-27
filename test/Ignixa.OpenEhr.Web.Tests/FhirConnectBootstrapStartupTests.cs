// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Web.Composition;
using Medino;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The host sends <see cref="BootstrapFhirConnectCommand"/> for every configured FHIR integration tenant before it serves
/// requests, and a problem for any tenant fails startup naming the tenant and the problem's fixed text.
/// </summary>
public sealed class FhirConnectBootstrapStartupTests : IDisposable
{
    private readonly BootstrapFolder _folder = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenInjectedTemplateLifecycleContention_WhenReloaded_ThenItReturnsTheStandardRetryableProblem(bool cleanupFails)
    {
        const int tenant = 3;
        var store = Substitute.For<ITemplateStore, ITemplateLifecycle>();
        var lifecycle = (ITemplateLifecycle)store;
        lifecycle.ProvisionAsync(Arg.Any<TenantId>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<TemplateRecord>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TemplateLifecycleContentionException());
        lifecycle.ProtectAsync(Arg.Any<TenantId>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, TemplateRevision>>(), Arg.Any<CancellationToken>())
            .Returns(args => cleanupFails && args.Arg<string>().StartsWith(BootstrapFhirConnectHandler.PendingOwnerPrefix, StringComparison.Ordinal)
                ? Task.FromException<TemplateProtectionResult>(new ObjectDisposedException("private cleanup payload"))
                : Task.FromResult(TemplateProtectionResult.Protected));
        await using WebFactory factory = _folder.Configure(new WebFactory(), withBootstrapPath: true, tenant)
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithContainer(builder => builder.RegisterInstance(store).As<ITemplateStore>());
        using HttpClient client = factory.CreateClient();
        _folder.CopyBloodPressure(tenant);

        using HttpResponseMessage response = await client.PostAsync("/tenant/3/admin/fhir-connect/$reload", null);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldBe(TimeSpan.FromSeconds(1));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("code").GetInt32().ShouldBe(503);
        body.RootElement.GetProperty("message").GetString().ShouldBe("The server cannot reload FHIR Connect now; retry later.");
        body.RootElement.GetProperty("errors").GetArrayLength().ShouldBe(0);
        factory.Services.GetRequiredService<FhirConnectEngineRegistry>().TryGet(new TenantId(tenant), out _).ShouldBeFalse();
        if (cleanupFails)
        {
            factory.Logs.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning
                && entry.Message == "FHIR Connect bootstrap could not release its pending template protection."
                && entry.Exception == null);
            factory.Logs.Entries.SelectMany(entry => entry.Texts).ShouldNotContain(text =>
                text.Contains("private cleanup payload", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task GivenTwoTenantsWithBootstrapFolders_WhenHostStarts_ThenEachHasItsEngineAndTemplates()
    {
        _folder.CopyBloodPressure(3);
        _folder.CopyBloodPressure(4);
        await using WebFactory factory = _folder.Configure(new WebFactory(), withBootstrapPath: true, 3, 4);
        using HttpClient client = factory.CreateClient();

        FhirConnectEngineRegistry registry = factory.Services.GetRequiredService<FhirConnectEngineRegistry>();
        ITemplateStore templates = factory.Services.GetRequiredService<ITemplateStore>();

        foreach (int tenant in (int[])[3, 4])
        {
            registry.TryGet(new TenantId(tenant), out FhirConnectTenantEngine? engine).ShouldBeTrue();
            engine.TemplateIds.ShouldBe([BootstrapFolder.BloodPressureTemplateId]);
            (await templates.GetAsync(new TenantId(tenant), BootstrapFolder.BloodPressureTemplateId, CancellationToken.None)).ShouldNotBeNull();
        }

        factory.Logs.Entries.ShouldContain(entry => entry.Level == LogLevel.Information
            && entry.Message == "FHIR Connect bootstrap of tenant 3: engine registered True, 1 templates provisioned, 0 unchanged, 3 mapping documents loaded, 1 mappable templates, 0 warnings.");
    }

    [Fact]
    public void GivenATenantWhoseOptIsRefused_WhenHostStarts_ThenStartupFailsNamingTheTenantAndTheFileButNotTheBootstrapPath()
    {
        _folder.CopyBloodPressure(3);
        _folder.CopyBloodPressure(4);
        _folder.Write(4, Path.Combine("templates", "broken.opt"), "not an OPT");
        using WebFactory factory = _folder.Configure(new WebFactory(), withBootstrapPath: true, 3, 4);

        string failure = factory.StartupFailure();

        failure.ShouldContain("InvalidOperationException: FHIR Connect bootstrap of tenant 4 failed; the host will not start.");
        failure.ShouldContain("The OPT file templates/broken.opt is refused: ");
        failure.ShouldNotContain(_folder.Root);
    }

    [Fact]
    public void GivenABootstrapPathThatDoesNotExist_WhenHostStarts_ThenStartupFailsWithTheFixedSentence()
    {
        using WebFactory factory = _folder.Configure(new WebFactory(), withBootstrapPath: false, 3)
            .WithSetting("OpenEhr:FhirIntegration:BootstrapPath", Path.Combine(_folder.Root, "missing"));

        string failure = factory.StartupFailure();

        failure.ShouldContain("FHIR Connect bootstrap of tenant 3 failed; the host will not start. The FHIR integration bootstrap path does not exist.");
        failure.ShouldNotContain(_folder.Root);
    }

    [Fact]
    public async Task GivenTenantsButNoBootstrapPath_WhenHostStarts_ThenItStartsWithoutEngines()
    {
        await using WebFactory factory = _folder.Configure(new WebFactory(), withBootstrapPath: false, 3, 4);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.IsSuccessStatusCode.ShouldBeTrue();
        FhirConnectEngineRegistry registry = factory.Services.GetRequiredService<FhirConnectEngineRegistry>();
        registry.TryGet(new TenantId(3), out _).ShouldBeFalse();
        registry.TryGet(new TenantId(4), out _).ShouldBeFalse();
    }

    // A FHIR integration tenant must be one this host serves: its FHIR Connect routes would never resolve, and its
    // bootstrap would provision templates for a tenant no route reaches. The check runs when the options are first read,
    // before anything is sent.
    [Fact]
    public void GivenAFhirIntegrationTenantTheHostDoesNotServe_WhenHostStarts_ThenStartupFailsNamingTheKeyAndNothingIsSent()
    {
        _folder.CopyBloodPressure(11);
        IMediator mediator = Substitute.For<IMediator>();
        using WebFactory factory = _folder.ConfigureFhirIntegration(BootstrapFolder.Serve(new WebFactory(), 1), withBootstrapPath: true, 11)
            .WithContainer(builder => builder.RegisterInstance(mediator).As<IMediator>());

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:FhirIntegration:Tenants[0].TenantId: the tenant is not served by this host.");
        mediator.ReceivedCalls().ShouldBeEmpty();
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.StartsWith("FHIR Connect bootstrap of tenant", StringComparison.Ordinal));
    }

    // In single-tenant mode the host serves exactly its one tenant (the registry's SingleTenantId); the FHIR Connect routes
    // are tenant-qualified, so only that tenant can be a FHIR integration tenant.
    [Theory]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public async Task GivenSingleTenantMode_WhenAFhirIntegrationTenantIsConfigured_ThenOnlyTheServedTenantStarts(int tenantId, bool starts)
    {
        _folder.CopyBloodPressure(tenantId);
        await using WebFactory factory = _folder.ConfigureFhirIntegration(new WebFactory(), withBootstrapPath: true, tenantId)
            .WithSetting("OpenEhr:Tenancy:Mode", "SingleTenant")
            .WithSetting("OpenEhr:Tenancy:Tenants:0:TenantId", "1");

        if (starts)
        {
            using HttpClient client = factory.CreateClient();
            factory.Services.GetRequiredService<FhirConnectEngineRegistry>().TryGet(new TenantId(tenantId), out _).ShouldBeTrue();
        }
        else
        {
            factory.StartupFailure().ShouldContain("OpenEhr:FhirIntegration:Tenants[0].TenantId: the tenant is not served by this host.");
        }
    }

    // Schema deployment still runs in StartingAsync. Successful deployment alone does not grant SQL readiness.
    [Fact]
    public async Task GivenApplySchemaOnStartupAndOfflineSql_WhenHostStarts_ThenDeploymentDoesNotGrantReadiness()
    {
        await using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", "Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;Integrated Security=true;Encrypt=True;Connect Timeout=1")
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true")
            .WithContainer(builder => Autofac.RegistrationExtensions.RegisterInstance<SchemaDeployment>(builder, (_, _) => Task.CompletedTask));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage liveness = await client.GetAsync("/health/live");
        using HttpResponseMessage readiness = await client.GetAsync("/health/ready");

        liveness.StatusCode.ShouldBe(HttpStatusCode.OK);
        readiness.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    // The opt-in deployment is still awaited even when configuration requests concurrent startup. The
    // offline SQL host cannot proceed to bootstrap without authority after deployment succeeds.
    [Theory]
    [InlineData("true")]
    [InlineData(null)]
    public async Task GivenASlowSchemaDeploymentAndOfflineSql_WhenHostStarts_ThenItWaitsForDeploymentButDoesNotBootstrap(string? concurrently)
    {
        bool deployed = false;
        ConcurrentQueue<bool> deployedWhenBootstrapped = new();
        IMediator mediator = Substitute.For<IMediator>();
        mediator.SendAsync(Arg.Any<BootstrapFhirConnectCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                deployedWhenBootstrapped.Enqueue(Volatile.Read(ref deployed));
                return Task.FromResult(new OpenEhrResult<FhirConnectBootstrapView>(FhirConnectBootstrapView.NoEngine));
            });
        WebFactory factory = _folder.Configure(new WebFactory(), withBootstrapPath: false, 3)
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", "Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;Integrated Security=true;Encrypt=True;Connect Timeout=1")
            .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true")
            .WithContainer(builder =>
            {
                builder.RegisterInstance(mediator).As<IMediator>();
                builder.RegisterInstance<SchemaDeployment>(async (_, cancellationToken) =>
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
                    Volatile.Write(ref deployed, true);
                });
            });
        if (concurrently is not null)
        {
            factory.WithSetting("servicesStartConcurrently", concurrently);
        }

        await using (factory)
        {
            using HttpClient client = factory.CreateClient();

            Volatile.Read(ref deployed).ShouldBeTrue();
            deployedWhenBootstrapped.ShouldBeEmpty();
            using HttpResponseMessage readiness = await client.GetAsync("/health/ready");
            readiness.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            factory.Services.GetRequiredService<IOptions<HostOptions>>().Value.ServicesStartConcurrently.ShouldBeFalse();
        }
    }

    // A failure inside the bootstrap (the store, the file system, the mediator) can carry operational paths in its message
    // and inner exceptions. Startup still fails, but neither the failure nor any log entry, state value or scope of any
    // category, at Trace, carries them: the log names the tenant, the exception types and value-free stack frames.
    [Fact]
    public void GivenABootstrapThatThrows_WhenHostStarts_ThenStartupFailsAndNothingCarriesTheExceptionText()
    {
        const string Marker = "Zq7";
        IMediator mediator = Substitute.For<IMediator>();
        mediator.SendAsync(Arg.Any<BootstrapFhirConnectCommand>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(
                @"Could not read C:\Secret\Zq7Path\templates\x.opt.",
                new IOException(@"Access to the path 'C:\Secret\Zq7Path\inner' is denied.")));
        using WebFactory factory = _folder.Configure(TracingFactory(), withBootstrapPath: false, 3)
            .WithContainer(builder => builder.RegisterInstance(mediator).As<IMediator>());

        string failure = factory.StartupFailure();

        factory.Logs.Entries.SelectMany(entry => entry.Texts).Where(text => text.Contains(Marker, StringComparison.Ordinal)).ShouldBeEmpty();
        factory.Logs.Scopes.Where(text => text.Contains(Marker, StringComparison.Ordinal)).ShouldBeEmpty();
        RecordedLogEntry logged = factory.Logs.Entries.Where(entry =>
            entry.Category == "Ignixa.OpenEhr.Web.Composition.FhirConnectBootstrapService" && entry.Level == LogLevel.Error).ShouldHaveSingleItem();
        logged.Exception.ShouldBeNull();
        failure.ShouldBe("InvalidOperationException: FHIR Connect bootstrap of tenant 3 failed; the host will not start.");
        logged.Message.ShouldStartWith(
            "FHIR Connect bootstrap of tenant 3 failed; the host will not start. Exception types: System.InvalidOperationException, System.IO.IOException. Stack frames:");
        logged.Message.ShouldNotContain(".cs:line", Case.Insensitive);
    }

    // The bootstrap's scope is disposed inside the redacting handler too: a scoped service that throws on disposal (here
    // the mediator itself, after a successful bootstrap) fails startup with the fixed text, and its message reaches no log.
    [Fact]
    public void GivenAScopedServiceThatThrowsOnDisposal_WhenHostStarts_ThenStartupFailsAndNothingCarriesTheExceptionText()
    {
        const string Marker = "Zq7";
        using WebFactory factory = _folder.Configure(TracingFactory(), withBootstrapPath: false, 3)
            .WithContainer(builder => builder.Register(_ => new DisposeThrowingMediator()).As<IMediator>().InstancePerLifetimeScope());

        string failure = factory.StartupFailure();

        factory.Logs.Entries.SelectMany(entry => entry.Texts).Where(text => text.Contains(Marker, StringComparison.Ordinal)).ShouldBeEmpty();
        factory.Logs.Scopes.Where(text => text.Contains(Marker, StringComparison.Ordinal)).ShouldBeEmpty();
        failure.ShouldBe("InvalidOperationException: FHIR Connect bootstrap of tenant 3 failed; the host will not start.");
        factory.Logs.Entries.ShouldContain(entry =>
            entry.Category == "Ignixa.OpenEhr.Web.Composition.FhirConnectBootstrapService"
            && entry.Level == LogLevel.Error
            && entry.Message.StartsWith(
                "FHIR Connect bootstrap of tenant 3 failed; the host will not start. Exception types: System.InvalidOperationException. Stack frames:",
                StringComparison.Ordinal));
    }

    public void Dispose() => _folder.Dispose();

    private static WebFactory TracingFactory() => new WebFactory()
        .WithSetting("Logging:LogLevel:Default", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.Extensions.Hosting", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.Hosting.Lifetime", "Trace");

    // Bootstraps every tenant without an engine, then fails when its lifetime scope disposes it.
    private sealed class DisposeThrowingMediator : IMediator, IAsyncDisposable
    {
        public Task SendAsync<TCommand>(TCommand command, CancellationToken cancellationToken)
            where TCommand : ICommand =>
            Task.CompletedTask;

        public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken) =>
            Task.FromResult((TResponse)(object)new OpenEhrResult<FhirConnectBootstrapView>(FhirConnectBootstrapView.NoEngine));

        public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
            where TNotification : INotification =>
            Task.CompletedTask;

        public ValueTask DisposeAsync() =>
            throw new InvalidOperationException(@"Could not flush C:\Secret\Zq7Path\scope.");
    }
}