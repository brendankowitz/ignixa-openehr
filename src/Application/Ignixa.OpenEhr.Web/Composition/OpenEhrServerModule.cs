// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Composes the server behind the Api: the Application layer with the bound <see cref="OpenEhrApplicationOptions"/>, and
/// the data layer chosen by <c>OpenEhr:Storage:Provider</c>. This is the one place a storage provider is selected (the SQL
/// Server data layer joins here). Pair it with <see cref="OpenEhrServerServiceCollectionExtensions.AddOpenEhrServer"/>.
/// </summary>
internal sealed class OpenEhrServerModule(IConfiguration configuration) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        // Registered before the Application module, whose IfNotRegistered default is then skipped. Resolving it runs the
        // options setup and validator, and the module resolves the system id provider while the container is built, so
        // invalid settings fail the host build with an OptionsValidationException.
        builder.Register(context => context.Resolve<IOptions<OpenEhrApplicationOptions>>().Value)
            .As<OpenEhrApplicationOptions>()
            .SingleInstance();
        builder.RegisterModule<OpenEhrApplicationModule>();

        var storage = new OpenEhrStorageOptions();
        configuration.GetSection(OpenEhrStorageOptions.SectionName).Bind(storage);
        if (storage.IsInMemory)
        {
            builder.RegisterModule<InMemoryDataLayerModule>();
        }

        // Any other provider registers nothing: OpenEhrStorageOptionsValidator fails the host start before a request.
    }
}
