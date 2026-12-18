// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

public sealed class InMemoryDataLayerModuleTests
{
    [Fact]
    public void GivenTheModule_WhenEveryStorePortIsResolved_ThenAllAreTheSameSingletonStore()
    {
        using IContainer container = Build();

        object[] resolved =
        [
            container.Resolve<IOpenEhrUnitOfWork>(),
            container.Resolve<IEhrStore>(),
            container.Resolve<ISubjectLinkStore>(),
            container.Resolve<IVersionedObjectStore>(),
            container.Resolve<IContributionStore>(),
            container.Resolve<ITemplateStore>(),
            container.Resolve<ITemplateSummaryStore>(),
            container.Resolve<IIngestionStore>(),
        ];

        resolved.ShouldAllBe(instance => ReferenceEquals(instance, resolved[0]));
        resolved[0].ShouldBeOfType<InMemoryOpenEhrStore>();
    }

    [Fact]
    public void GivenTheModule_WhenResolvedTwice_ThenTheStoreIsASingleton()
    {
        using IContainer container = Build();

        container.Resolve<IEhrStore>().ShouldBeSameAs(container.Resolve<IEhrStore>());
        container.Resolve<IOpenEhrUnitOfWork>().ShouldBeSameAs(container.Resolve<IOpenEhrUnitOfWork>());
    }

    [Fact]
    public void GivenTheModule_WhenTheAqlExecutorIsResolved_ThenItIsTheInMemorySingleton()
    {
        using IContainer container = Build();

        IAqlExecutor executor = container.Resolve<IAqlExecutor>();

        executor.ShouldBeOfType<InMemoryAqlExecutor>();
        executor.ShouldBeSameAs(container.Resolve<IAqlExecutor>());
    }

    [Fact]
    public async Task GivenADigesterAndAClockInTheContainer_WhenTheStorePurges_ThenItUsesThem()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 18, 3, 4, 5, 678, TimeSpan.Zero));
        var builder = new ContainerBuilder();
        builder.RegisterInstance(new HmacSourceKeyDigester(new TestPurgeKeyProvider(TestPurgeKeyProvider.FirstKey))).As<ISourceKeyDigester>();
        builder.RegisterInstance(clock).As<TimeProvider>();
        builder.RegisterModule<InMemoryDataLayerModule>();
        using IContainer container = builder.Build();
        var tenant = new TenantId(1);
        var ehrId = Guid.NewGuid();
        var composition = Guid.NewGuid();
        IOpenEhrUnitOfWork unitOfWork = container.Resolve<IOpenEhrUnitOfWork>();
        await unitOfWork.CommitAsync(tenant, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), null, OpenEhrTestRm.At(0)), null, CancellationToken.None);
        await unitOfWork.CommitAsync(
            tenant,
            OpenEhrTestWrites.CreateComposition(ehrId, composition, OpenEhrTestRm.At(1)),
            OpenEhrTestWrites.Ingestion(OpenEhrTestWrites.SourceVersion(), ehrId, composition),
            CancellationToken.None);

        PurgeResult result = await unitOfWork.ShouldBeAssignableTo<IPhysicalDelete>().ShouldNotBeNull().PurgeAsync(
            tenant, PurgeTarget.Ehr(ehrId), new PurgeAudit("admin", PurgeReason.GdprErasure), 100, CancellationToken.None);

        PurgeTombstone tombstone = result.ShouldBeOfType<PurgeResult.Purged>().Tombstone;
        tombstone.DeletedAt.ShouldBe(clock.Now);
        tombstone.SourceKeys.ShouldHaveSingleItem().KeyId.ShouldBe(TestPurgeKeyProvider.FirstKey.KeyId);
    }

    [Fact]
    public async Task GivenNoDigesterInTheContainer_WhenTheStorePurgesAnEhrWithASource_ThenItFailsClosedAndChangesNothing()
    {
        using IContainer container = Build();
        var tenant = new TenantId(1);
        var ehrId = Guid.NewGuid();
        var composition = Guid.NewGuid();
        IOpenEhrUnitOfWork unitOfWork = container.Resolve<IOpenEhrUnitOfWork>();
        await unitOfWork.CommitAsync(tenant, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), null, OpenEhrTestRm.At(0)), null, CancellationToken.None);
        await unitOfWork.CommitAsync(
            tenant,
            OpenEhrTestWrites.CreateComposition(ehrId, composition, OpenEhrTestRm.At(1)),
            OpenEhrTestWrites.Ingestion(OpenEhrTestWrites.SourceVersion(), ehrId, composition),
            CancellationToken.None);

        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => ((IPhysicalDelete)unitOfWork).PurgeAsync(
            tenant, PurgeTarget.Ehr(ehrId), new PurgeAudit("admin", PurgeReason.GdprErasure), 100, CancellationToken.None));

        (await container.Resolve<IEhrStore>().GetAsync(tenant, ehrId, CancellationToken.None)).ShouldNotBeNull();
    }

    private static IContainer Build()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule<InMemoryDataLayerModule>();
        return builder.Build();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
