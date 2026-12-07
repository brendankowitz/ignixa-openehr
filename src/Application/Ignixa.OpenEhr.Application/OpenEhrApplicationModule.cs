// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Autofac;
using Medino;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Registers the openEHR application layer: every <see cref="IRequestHandler{TRequest, TResponse}"/> in this assembly,
/// and, unless the host registered its own, <see cref="OpenEhrApplicationOptions"/> (defaults), the
/// <see cref="ConfiguredSystemIdProvider"/> as <see cref="ISystemIdProvider"/> and <see cref="TimeProvider.System"/>.
/// The storage ports come from a data layer module.
/// </summary>
public sealed class OpenEhrApplicationModule : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterAssemblyTypes(ThisAssembly)
            .AsClosedTypesOf(typeof(IRequestHandler<,>))
            .InstancePerDependency();
        builder.RegisterType<OpenEhrApplicationOptions>()
            .SingleInstance()
            .IfNotRegistered(typeof(OpenEhrApplicationOptions));
        builder.RegisterType<ConfiguredSystemIdProvider>()
            .As<ISystemIdProvider>()
            .SingleInstance()
            .IfNotRegistered(typeof(ISystemIdProvider));
        builder.RegisterInstance(TimeProvider.System)
            .As<TimeProvider>()
            .IfNotRegistered(typeof(TimeProvider));
    }
}