// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Application.Admin;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Tests.Admin;

public sealed class PurgeRegistrationTests
{
    private static readonly TenantId Tenant = new(1);

    [Fact]
    public void GivenTheOptions_WhenBuilt_ThenTheBoundIsTenThousandAndOnlyAPositiveBoundIsAccepted()
    {
        var options = new PhysicalDeleteOptions();

        options.MaxRowsPerPurge.ShouldBe(10000);
        Should.Throw<ArgumentOutOfRangeException>(() => options.MaxRowsPerPurge = 0);
        Should.Throw<ArgumentOutOfRangeException>(() => options.MaxRowsPerPurge = -1);
        options.MaxRowsPerPurge = 1;
        options.MaxRowsPerPurge.ShouldBe(1);
    }

    [Fact]
    public async Task GivenTheModulesAlone_WhenAnEhrIsPurged_ThenNotSupportedForWantOfAPurgeKey()
    {
        using IContainer container = Build(_ => { });
        EhrView ehr = await CreateEhrAsync(container);

        OpenEhrResult<PurgeView> result = await PurgeAsync(container, ehr.EhrId);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server is not configured to tombstone purged data."));
        container.Resolve<IPurgeKeyProvider>().ShouldBeSameAs(NoPurgeKeys.Instance);
        container.Resolve<ISourceKeyDigester>().ShouldBeOfType<HmacSourceKeyDigester>();
        container.Resolve<PhysicalDeleteOptions>().ShouldBeSameAs(container.Resolve<PhysicalDeleteOptions>());
    }

    [Fact]
    public async Task GivenAHostThatRegistersTheEphemeralKeyProvider_WhenAnEhrIsPurged_ThenTheStoreUsesTheApplicationsDigester()
    {
        using IContainer container = Build(builder => builder.RegisterType<EphemeralPurgeKeyProvider>().As<IPurgeKeyProvider>().SingleInstance());
        EhrView ehr = await CreateEhrAsync(container);

        OpenEhrResult<PurgeView> result = await PurgeAsync(container, ehr.EhrId);

        result.Value.AlreadyPurged.ShouldBeFalse();
        container.Resolve<IPurgeKeyProvider>().ShouldBeOfType<EphemeralPurgeKeyProvider>();
        (await container.Resolve<IEhrStore>().GetAsync(Tenant, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public void GivenTwoEphemeralProviders_WhenTheirKeysAreRead_ThenEachHasItsOwnRandomKeyForEveryTenant()
    {
        var first = new EphemeralPurgeKeyProvider();
        var second = new EphemeralPurgeKeyProvider();

        PurgeKey key = first.GetCurrentKey(Tenant).ShouldNotBeNull();
        first.GetCurrentKey(new TenantId(2)).ShouldBeSameAs(key);
        first.FindKey(Tenant, key.KeyId).ShouldBeSameAs(key);
        first.FindKey(Tenant, "other").ShouldBeNull();
        key.KeyId.ShouldStartWith("ephemeral-");
        PurgeKey.IsValidKeyId(key.KeyId).ShouldBeTrue();
        second.GetCurrentKey(Tenant).ShouldNotBeNull().KeyId.ShouldNotBe(key.KeyId);
        new HmacSourceKeyDigester(first).Digest(Tenant, new Domain.Ingestion.SourceResourceKey("e", "t", "i"))
            .ShouldNotBe(new HmacSourceKeyDigester(second).Digest(Tenant, new Domain.Ingestion.SourceResourceKey("e", "t", "i")));
    }

    private static IContainer Build(Action<ContainerBuilder> host)
    {
        var builder = new ContainerBuilder();
        host(builder);
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        return builder.Build();
    }

    private static async Task<EhrView> CreateEhrAsync(IContainer container) =>
        (await container.Resolve<IRequestHandler<CreateEhrCommand, OpenEhrResult<EhrView>>>()
            .HandleAsync(new CreateEhrCommand(Tenant, null, AuditInput.Empty), CancellationToken.None)).Value;

    private static Task<OpenEhrResult<PurgeView>> PurgeAsync(IContainer container, Guid ehrId) =>
        container.Resolve<IRequestHandler<PurgeEhrCommand, OpenEhrResult<PurgeView>>>()
            .HandleAsync(new PurgeEhrCommand(Tenant, ehrId, "admin-1", PurgeReason.GdprErasure), CancellationToken.None);
}
