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
/// The storage ports come from a data layer module; a host's own registrations count only when made before this module
/// is registered (Autofac's <c>IfNotRegistered</c>). The configured provider is activated when the container is built,
/// so invalid system ids fail <c>Build()</c> (with the provider's <see cref="ArgumentException"/> inside Autofac's
/// exception) rather than the first write; a host that registers its own provider first skips it entirely.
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
            .AutoActivate()
            .IfNotRegistered(typeof(ISystemIdProvider));
        builder.RegisterInstance(TimeProvider.System)
            .As<TimeProvider>()
            .IfNotRegistered(typeof(TimeProvider));
    }
}