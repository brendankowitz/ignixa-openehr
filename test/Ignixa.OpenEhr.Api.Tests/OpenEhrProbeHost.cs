// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Autofac.Extensions.DependencyInjection;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>
/// A small in-memory host that wires the Api exactly as the Web project does and additionally maps a tenant-scoped
/// <c>GET /probe</c> that returns the resolved tenant id. The Api maps only the anonymous tenant-agnostic OPTIONS, so
/// tenant authorization and resolution are observable only through this test-only endpoint. Defaults match the Web
/// project's appsettings.json (SingleTenant, tenant 1, JwtBearer without an authority); the JwtBearer scheme trusts the
/// <see cref="TestTokens"/> key.
/// </summary>
internal sealed class OpenEhrProbeHost : IDisposable, IAsyncDisposable
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["OpenEhr:Tenancy:Mode"] = "SingleTenant",
        ["OpenEhr:Tenancy:Tenants:0:TenantId"] = "1",
        ["OpenEhr:Authentication:Mode"] = "JwtBearer",
        ["OpenEhr:Authentication:Audience"] = TestTokens.Audience,
    };

    private readonly List<Action<ContainerBuilder>> _containerActions = [];
    private string _environment = Environments.Development;
    private bool _trustTestSigningKey = true;
    private WebApplication? _app;

    public static OpenEhrProbeHost LocalDemo() => new OpenEhrProbeHost().WithSetting("OpenEhr:Authentication:Mode", "LocalDemo");

    /// <summary>A host with tenants 1 and 2 in <c>MultiTenant</c> mode.</summary>
    public static OpenEhrProbeHost MultiTenant() => new OpenEhrProbeHost()
        .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
        .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");

    public OpenEhrProbeHost WithSetting(string key, string? value)
    {
        _settings[key] = value;

        return this;
    }

    public OpenEhrProbeHost WithEnvironment(string environment)
    {
        _environment = environment;

        return this;
    }

    /// <summary>Leaves the JwtBearer scheme exactly as the Api configures it, so it trusts no test signing key.</summary>
    public OpenEhrProbeHost WithoutTestSigningKey()
    {
        _trustTestSigningKey = false;

        return this;
    }

    public OpenEhrProbeHost WithContainer(Action<ContainerBuilder> configure)
    {
        _containerActions.Add(configure);

        return this;
    }

    public async Task<HttpClient> CreateClientAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = _environment });
        builder.WebHost.UseTestServer();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(_settings);

        builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
        builder.Host.ConfigureContainer<ContainerBuilder>(container => container.RegisterModule<OpenEhrApiModule>());
        foreach (Action<ContainerBuilder> configure in _containerActions)
        {
            builder.Host.ConfigureContainer<ContainerBuilder>((_, container) => configure(container));
        }

        builder.Services.AddOpenEhrApi(builder.Configuration);
        if (_trustTestSigningKey)
        {
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
                options.TokenValidationParameters.IssuerSigningKey = TestTokens.SigningKey;
            });
        }

        _app = builder.Build();
        _app.UseOpenEhrApi();
        _app.MapOpenEhrApi();
        MapProbes(_app);
        await _app.StartAsync();

        return _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    public void Dispose() => ((IDisposable?)_app)?.Dispose();

    private static void MapProbes(WebApplication app)
    {
        app.MapGroup(OpenEhrRoutes.TenantBase).WithOpenEhrTenantScope(routeQualified: true).MapGet("/probe", ProbeTenant);

        if (app.Services.GetRequiredService<ITenantRegistry>().Mode == TenancyMode.SingleTenant)
        {
            app.MapGroup(OpenEhrRoutes.SingleTenantBase).WithOpenEhrTenantScope(routeQualified: false).MapGet("/probe", ProbeTenant);
        }
    }

    private static IResult ProbeTenant(TenantContext tenant) => TypedResults.Ok(tenant.TenantId.Value);
}
