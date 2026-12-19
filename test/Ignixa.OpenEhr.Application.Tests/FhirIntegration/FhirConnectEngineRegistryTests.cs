// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>Ruling 8: the registry holds one engine per tenant, and overlapping bootstraps install in the order they started.</summary>
public sealed class FhirConnectEngineRegistryTests
{
    private static readonly TenantId TenantA = new(1);
    private static readonly TenantId TenantB = new(2);
    private static readonly Dictionary<string, TemplateRevision> NoTemplates = [];

    [Fact]
    public void GivenAnInstalledEngine_WhenALaterBootstrapInstalls_ThenItReplacesItForThatTenantOnly()
    {
        var registry = new FhirConnectEngineRegistry();
        FhirConnectTenantEngine first = Engine();
        FhirConnectTenantEngine second = Engine();
        FhirConnectTenantEngine other = Engine();
        registry.TryInstall(TenantA, registry.NextTicket(), first, NoTemplates).ShouldBeTrue();
        registry.TryInstall(TenantB, registry.NextTicket(), other, NoTemplates).ShouldBeTrue();

        registry.TryInstall(TenantA, registry.NextTicket(), second, NoTemplates).ShouldBeTrue();

        registry.TryGet(TenantA, out FhirConnectTenantEngine? a).ShouldBeTrue();
        a.ShouldBeSameAs(second);
        registry.TryGet(TenantB, out FhirConnectTenantEngine? b).ShouldBeTrue();
        b.ShouldBeSameAs(other);
    }

    [Fact]
    public void GivenTwoOverlappingBootstraps_WhenTheEarlierFinishesLast_ThenTheLaterOnesResultStays()
    {
        var registry = new FhirConnectEngineRegistry();
        long earlier = registry.NextTicket();
        long later = registry.NextTicket();
        FhirConnectTenantEngine fresh = Engine();
        registry.TryInstall(TenantA, later, fresh, NoTemplates).ShouldBeTrue();

        registry.TryInstall(TenantA, earlier, Engine(), NoTemplates).ShouldBeFalse();
        registry.TryInstall(TenantA, earlier, engine: null, NoTemplates).ShouldBeFalse();

        registry.TryGet(TenantA, out FhirConnectTenantEngine? installed).ShouldBeTrue();
        installed.ShouldBeSameAs(fresh);
    }

    [Fact]
    public void GivenAnInstalledEngine_WhenALaterBootstrapFindsNoFolder_ThenTheTenantHasNoEngineAndAnEarlierCannotReinstateIt()
    {
        var registry = new FhirConnectEngineRegistry();
        long earlier = registry.NextTicket();
        registry.TryInstall(TenantA, registry.NextTicket(), Engine(), NoTemplates).ShouldBeTrue();

        registry.TryInstall(TenantA, registry.NextTicket(), engine: null, NoTemplates).ShouldBeTrue();
        registry.TryInstall(TenantA, earlier, Engine(), NoTemplates).ShouldBeFalse();

        registry.TryGet(TenantA, out _).ShouldBeFalse();
    }

    private static FhirConnectTenantEngine Engine() =>
        new(new FhirConnectEngine(FhirConnectRepository.Load([]).Repository), ["T"]);
}
