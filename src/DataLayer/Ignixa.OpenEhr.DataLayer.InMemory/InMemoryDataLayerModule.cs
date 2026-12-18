// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// Registers the in-memory data layer: one <see cref="InMemoryOpenEhrStore"/> singleton as every storage port it
/// implements (so all ports see the same state), and <see cref="InMemoryAqlExecutor"/> as <see cref="IAqlExecutor"/>.
/// The store is built with the container's <see cref="Domain.Purge.ISourceKeyDigester"/> and <see cref="TimeProvider"/>
/// when it has both (the application module registers them), so the physical delete digests with the application's purge
/// keys; otherwise with no purge keys and the system clock.
/// </summary>
public sealed class InMemoryDataLayerModule : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<InMemoryOpenEhrStore>().AsImplementedInterfaces().SingleInstance();
        builder.RegisterType<InMemoryAqlExecutor>().As<IAqlExecutor>().SingleInstance();
    }
}
