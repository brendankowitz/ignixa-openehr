// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>Options registration for <see cref="OpenEhrServerModule"/>.</summary>
internal static class OpenEhrServerServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="OpenEhrStorageOptions"/> (<c>OpenEhr:Storage</c>), <see cref="OpenEhrApplicationOptions"/>
    /// and its feature options (<c>OpenEhr:Application</c>), <see cref="FhirIntegrationOptions"/> (<c>OpenEhr:FhirIntegration</c>) and
    /// <see cref="FhirSyncOptions"/> (<c>OpenEhr:FhirSync</c>), each bound
    /// setting by setting and validated when the host starts, and makes the host start its services one after another
    /// (<see cref="HostOptions.ServicesStartConcurrently"/> false, whatever the configuration says), which the order of
    /// <see cref="OpenEhrServerModule"/>'s lifecycle services relies on.
    /// </summary>
    public static IServiceCollection AddOpenEhrServer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OpenEhrStorageOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrStorageOptions>>(new OpenEhrStorageOptionsSetup(configuration));

        services.AddOptions<OpenEhrApplicationOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrApplicationOptions>>(new OpenEhrApplicationOptionsSetup(configuration));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrApplicationOptions>, OpenEhrApplicationOptionsValidator>());

        var featureOptionsSetup = new ApplicationFeatureOptionsSetup(configuration);
        services.AddOptions<AqlGuardrailOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<AqlGuardrailOptions>>(featureOptionsSetup);
        services.AddOptions<DirectoryGuardrailOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<DirectoryGuardrailOptions>>(featureOptionsSetup);
        services.AddOptions<TemplateUploadOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<TemplateUploadOptions>>(featureOptionsSetup);
        services.AddOptions<SdtOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<SdtOptions>>(featureOptionsSetup);

        services.AddOptions<FhirIntegrationOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<FhirIntegrationOptions>>(new FhirIntegrationOptionsSetup(configuration));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FhirIntegrationOptions>, FhirIntegrationOptionsValidation>());

        services.AddOptions<FhirSyncOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<FhirSyncOptions>>(new FhirSyncOptionsSetup(configuration));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FhirSyncOptions>, FhirSyncOptionsValidation>());

        // The lifecycle services depend on one another in registration order: the FHIR Connect bootstrap provisions
        // templates into the store, so it must start after the SQL Server schema deployment. The host starts them one
        // after another only while ServicesStartConcurrently is false, so that wins over any configured value.
        services.PostConfigure<HostOptions>(options => options.ServicesStartConcurrently = false);

        return services;
    }
}
