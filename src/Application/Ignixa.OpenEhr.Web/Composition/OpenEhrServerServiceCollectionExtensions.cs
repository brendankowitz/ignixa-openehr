// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>Options registration for <see cref="OpenEhrServerModule"/>.</summary>
internal static class OpenEhrServerServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="OpenEhrStorageOptions"/> (<c>OpenEhr:Storage</c>), <see cref="OpenEhrApplicationOptions"/>
    /// (<c>OpenEhr:Application</c>) and <see cref="FhirIntegrationOptions"/> (<c>OpenEhr:FhirIntegration</c>), each bound
    /// setting by setting and validated when the host starts.
    /// </summary>
    public static IServiceCollection AddOpenEhrServer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OpenEhrStorageOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrStorageOptions>>(new OpenEhrStorageOptionsSetup(configuration));

        services.AddOptions<OpenEhrApplicationOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrApplicationOptions>>(new OpenEhrApplicationOptionsSetup(configuration));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrApplicationOptions>, OpenEhrApplicationOptionsValidator>());

        services.AddOptions<FhirIntegrationOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<FhirIntegrationOptions>>(new FhirIntegrationOptionsSetup(configuration));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FhirIntegrationOptions>, FhirIntegrationOptionsValidation>());

        return services;
    }
}
