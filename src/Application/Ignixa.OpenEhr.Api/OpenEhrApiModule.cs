// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Api.Tenancy;

namespace Ignixa.OpenEhr.Api;

/// <summary>
/// Autofac registrations for the Api services this project owns. The host registers it with
/// <c>ConfigureContainer&lt;ContainerBuilder&gt;</c>. Autofac registrations override <c>IServiceCollection</c> ones, and a
/// later <c>ConfigureContainer</c> callback overrides this module, which is how tests substitute these services.
/// </summary>
public sealed class OpenEhrApiModule : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.RegisterType<ConfiguredTenantRegistry>().As<ITenantRegistry>().SingleInstance();
    }
}
