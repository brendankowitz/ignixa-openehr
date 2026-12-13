// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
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

    private static IContainer Build()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule<InMemoryDataLayerModule>();
        return builder.Build();
    }
}
