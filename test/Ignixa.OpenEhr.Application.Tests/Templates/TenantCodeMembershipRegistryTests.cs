// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Templates;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

public sealed class TenantCodeMembershipRegistryTests
{
    [Fact]
    public void GivenNoProviders_WhenAskingForATenant_ThenItHasNone()
    {
        var registry = new TenantCodeMembershipRegistry();

        registry.TryGet(new TenantId(1), out ICodeReferenceMembership? provider).ShouldBeFalse();
        provider.ShouldBeNull();
    }

    [Fact]
    public void GivenAProviderForOneTenant_WhenAskingForEachTenant_ThenOnlyThatTenantHasIt()
    {
        ICodeReferenceMembership source = Substitute.For<ICodeReferenceMembership>();
        var registry = new TenantCodeMembershipRegistry(
            new Dictionary<TenantId, ICodeReferenceMembership> { [new TenantId(1)] = source });

        registry.TryGet(new TenantId(1), out ICodeReferenceMembership? provider).ShouldBeTrue();
        provider.ShouldBeSameAs(source);
        registry.TryGet(new TenantId(2), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenTheSourceDictionaryChangesAfterConstruction_WhenAskingForATenant_ThenThePinnedProvidersAnswer()
    {
        ICodeReferenceMembership first = Substitute.For<ICodeReferenceMembership>();
        var providers = new Dictionary<TenantId, ICodeReferenceMembership> { [new TenantId(1)] = first };
        var registry = new TenantCodeMembershipRegistry(providers);

        providers[new TenantId(1)] = Substitute.For<ICodeReferenceMembership>();
        providers[new TenantId(2)] = Substitute.For<ICodeReferenceMembership>();

        registry.TryGet(new TenantId(1), out ICodeReferenceMembership? provider).ShouldBeTrue();
        provider.ShouldBeSameAs(first);
        registry.TryGet(new TenantId(2), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenAProviderForTheReservedTenant_WhenConstructing_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => new TenantCodeMembershipRegistry(
            new Dictionary<TenantId, ICodeReferenceMembership> { [default] = Substitute.For<ICodeReferenceMembership>() }));
    }

    [Fact]
    public void GivenANullProvider_WhenConstructing_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => new TenantCodeMembershipRegistry(
            new Dictionary<TenantId, ICodeReferenceMembership> { [new TenantId(1)] = null! }));
    }
}
