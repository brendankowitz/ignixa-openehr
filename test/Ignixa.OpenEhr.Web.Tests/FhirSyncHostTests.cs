// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Autofac.Core;
using Autofac.Core.Lifetime;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>The real host runs the FHIR sync job for its enabled sync tenants, and owns the job's source client.</summary>
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class FhirSyncHostTests : IDisposable
{
    private readonly BootstrapFolder _bootstrap = new();

    // No tenant folder in the bootstrap path, so tenant 4 has no FHIR Connect engine and every run is refused.
    [Fact]
    public async Task GivenAnEnabledSyncTenantWithoutAnEngine_WhenTheHostStarts_ThenTheJobRunsAndLogsTheRefusal()
    {
        await using WebFactory factory = SyncTenant(enabled: true);
        using HttpClient client = factory.CreateClient();

        int refusals = await factory.Logs.WaitForAsync(IsRefusal, 1, TimeSpan.FromSeconds(10));

        refusals.ShouldBe(1);
        factory.Services.GetServices<IHostedService>().OfType<FhirSyncHostedService>().ShouldHaveSingleItem();
        factory.Logs.Entries.Single(IsRefusal).Message.ShouldBe(
            "The FHIR sync job did not run for tenant 4; it tries again after its interval. FHIR Connect is not configured for this tenant.");
    }

    [Fact]
    public async Task GivenADisabledSyncTenant_WhenTheHostStarts_ThenTheJobLogsNothing()
    {
        await using WebFactory factory = SyncTenant(enabled: false);
        using HttpClient client = factory.CreateClient();

        factory.Logs.Entries.ShouldNotContain(entry => entry.Category == typeof(FhirSyncHostedService).FullName);
    }

    // The module registers the client once for every tenant, owned by the container: it owns two HTTP handlers, which
    // are released when the host is disposed.
    [Fact]
    public async Task GivenTheHost_WhenTheSourceClientIsResolved_ThenItIsOneInstanceTheContainerOwnsAndDisposes()
    {
        await using WebFactory factory = SyncTenant(enabled: false);
        using HttpClient client = factory.CreateClient();

        IFhirSourceClient first = factory.Services.GetRequiredService<IFhirSourceClient>();
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<IFhirSourceClient>().ShouldBeSameAs(first);
        }

        first.ShouldBeOfType<HttpFhirSourceClient>();
        IComponentRegistration registration = factory.Services.GetRequiredService<ILifetimeScope>()
            .ComponentRegistry.RegistrationsFor(new TypedService(typeof(IFhirSourceClient))).ShouldHaveSingleItem();
        registration.Lifetime.ShouldBeOfType<RootScopeLifetime>();
        registration.Sharing.ShouldBe(InstanceSharing.Shared);
        registration.Ownership.ShouldBe(InstanceOwnership.OwnedByLifetimeScope);
    }

    public void Dispose() => _bootstrap.Dispose();

    private static bool IsRefusal(RecordedLogEntry entry) =>
        entry.Category == typeof(FhirSyncHostedService).FullName && entry.Level == LogLevel.Warning;

    private WebFactory SyncTenant(bool enabled) => _bootstrap.Configure(new WebFactory(), withBootstrapPath: true, 4)
        .WithSetting("OpenEhr:FhirSync:Tenants:0:TenantId", "4")
        .WithSetting("OpenEhr:FhirSync:Tenants:0:Enabled", enabled ? "true" : "false")
        .WithSetting("OpenEhr:FhirSync:Tenants:0:Interval", "01:00:00")
        .WithSetting("OpenEhr:FhirSync:Tenants:0:InitialStart", "2026-12-01T00:00:00Z")
        .WithSetting("OpenEhr:FhirSync:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId);
}
