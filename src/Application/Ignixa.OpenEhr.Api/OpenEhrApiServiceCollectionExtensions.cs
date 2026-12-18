// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Authentication;
using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Routing;
using Medino.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api;

/// <summary>Service registration for the openEHR Api.</summary>
public static class OpenEhrApiServiceCollectionExtensions
{
    /// <summary>
    /// Registers options (bound from the <c>OpenEhr</c> section and validated at host start: tenancy, authentication,
    /// the Api limits, the AQL endpoints' settings and the interoperability settings), Medino, authentication with
    /// the JwtBearer and LocalDemo schemes, the authorization fallback policy that requires an authenticated user, and the
    /// <see cref="OpenEhrAuthorizationPolicies.TenantAccess"/> and <see cref="OpenEhrAuthorizationPolicies.Admin"/> policies.
    /// Pair it with <see cref="OpenEhrApiModule"/> in the Autofac container.
    /// </summary>
    public static IServiceCollection AddOpenEhrApi(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The binder ignores a value on the Tenants list itself (OpenEhr__Tenancy__Tenants=2, say), so the host would
        // silently serve other tenants than the one named; it is refused. An empty value names no tenant, as an empty
        // JSON array does not (and WebApplicationFactory passes every parent section of its settings with one).
        IConfigurationSection tenancy = configuration.GetSection(OpenEhrTenancyOptions.SectionName);
        services.AddOptions<OpenEhrTenancyOptions>()
            .Bind(tenancy)
            .Validate(
                _ => tenancy.GetSection(nameof(OpenEhrTenancyOptions.Tenants)).Value is not { Length: > 0 },
                $"{OpenEhrTenancyOptions.SectionName}:{nameof(OpenEhrTenancyOptions.Tenants)} must be a list of tenants.")
            .ValidateOnStart();
        services.AddOptions<OpenEhrAuthenticationOptions>()
            .Bind(configuration.GetSection(OpenEhrAuthenticationOptions.SectionName))
            .ValidateOnStart();
        services.AddOptions<OpenEhrApiOptions>()
            .Bind(configuration.GetSection(OpenEhrApiOptions.SectionName))
            .ValidateOnStart();
        services.AddOptions<OpenEhrAqlOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrAqlOptions>>(new OpenEhrAqlOptionsSetup(configuration));
        services.AddOptions<OpenEhrCompatibilityOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrCompatibilityOptions>>(new OpenEhrCompatibilityOptionsSetup(configuration));
        services.AddOptions<OpenEhrCanonicalXmlOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenEhrCanonicalXmlOptions>>(new OpenEhrCanonicalXmlOptionsSetup(configuration));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrTenancyOptions>, OpenEhrTenancyOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrAuthenticationOptions>, OpenEhrAuthenticationOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrApiOptions>, OpenEhrApiOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenEhrAqlOptions>, OpenEhrAqlOptionsValidator>());

        services.Configure<RouteOptions>(options =>
            options.SetParameterPolicy<OpenEhrTenantIdRouteConstraint>(OpenEhrTenantIdRouteConstraint.Name));

        services.AddMedino(typeof(OpenEhrApiModule).Assembly);

        services.AddAuthentication()
            .AddJwtBearer(OpenEhrAuthenticationSchemes.JwtBearer, _ => { })
            .AddScheme<AuthenticationSchemeOptions, LocalDemoAuthenticationHandler>(OpenEhrAuthenticationSchemes.LocalDemo, _ => { });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<AuthenticationOptions>, ConfigureOpenEhrAuthenticationOptions>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<JwtBearerOptions>, ConfigureOpenEhrJwtBearerOptions>());

        // Every endpoint needs an authenticated caller unless it opts out with AllowAnonymous (health, OPTIONS). Tenant
        // route groups additionally apply the TenantAccess policy (see WithOpenEhrTenantScope).
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, OpenEhrTenantAccessHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, OpenEhrAdminHandler>());
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(OpenEhrAuthorizationPolicies.TenantAccess, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new OpenEhrTenantAccessRequirement()))
            .AddPolicy(OpenEhrAuthorizationPolicies.Admin, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new OpenEhrTenantAccessRequirement(), new OpenEhrAdminRequirement()));

        return services;
    }
}
