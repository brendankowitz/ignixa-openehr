// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>Options registration for <see cref="OpenEhrServerModule"/>.</summary>
internal static class OpenEhrServerServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="OpenEhrStorageOptions"/> (<c>OpenEhr:Storage</c>) and <see cref="OpenEhrApplicationOptions"/>
    /// (<c>OpenEhr:Application</c>), both validated when the host starts.
    /// </summary>
    public static IServiceCollection AddOpenEhrServer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OpenEhrStorageOptions>()
            .Bind(configuration.GetSection(OpenEhrStorageOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrStorageOptions>, OpenEhrStorageOptionsValidator>());

        services.AddOptions<OpenEhrApplicationOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrApplicationOptions>>(new OpenEhrApplicationOptionsSetup(configuration));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrApplicationOptions>, OpenEhrApplicationOptionsValidator>());

        return services;
    }
}
