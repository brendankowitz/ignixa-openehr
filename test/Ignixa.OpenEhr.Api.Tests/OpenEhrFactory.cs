// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>
/// An in-memory host for the real Web entry point. Settings are applied lazily when the host is first started,
/// so they override <c>appsettings.json</c> (which, for arrays, merges by index: tenant index 0 is tenant 1).
/// </summary>
internal sealed class OpenEhrFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = [];
    private readonly List<Action<ContainerBuilder>> _containerActions = [];
    private readonly List<Action<IServiceCollection>> _serviceActions = [];
    private string _environment = "Development";

    public static OpenEhrFactory LocalDemo() => new OpenEhrFactory().WithSetting("OpenEhr:Authentication:Mode", "LocalDemo");

    /// <summary>
    /// Tenants 1 and 2 in <c>MultiTenant</c> mode with JwtBearer authentication that trusts the <see cref="TestTokens"/>
    /// key, so tenant authorization runs as in production.
    /// </summary>
    public static OpenEhrFactory MultiTenantJwt() => new OpenEhrFactory()
        .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
        .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2")
        .WithSetting("OpenEhr:Authentication:Mode", "JwtBearer")
        .WithSetting("OpenEhr:Authentication:Audience", TestTokens.Audience)
        .WithServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            options.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
            options.TokenValidationParameters.IssuerSigningKey = TestTokens.SigningKey;
        }));

    public OpenEhrFactory WithSetting(string key, string? value)
    {
        _settings[key] = value;

        return this;
    }

    public OpenEhrFactory WithEnvironment(string environment)
    {
        _environment = environment;

        return this;
    }

    public OpenEhrFactory WithContainer(Action<ContainerBuilder> configure)
    {
        _containerActions.Add(configure);

        return this;
    }

    public OpenEhrFactory WithServices(Action<IServiceCollection> configure)
    {
        _serviceActions.Add(configure);

        return this;
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // ConfigureTestContainer is a Startup-class feature and is ignored by minimal hosting, so container overrides
        // go through the host builder, which runs them after the app's own ConfigureContainer callback.
        foreach (Action<ContainerBuilder> configure in _containerActions)
        {
            builder.ConfigureContainer<ContainerBuilder>((_, container) => configure(container));
        }

        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        foreach ((string key, string? value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        foreach (Action<IServiceCollection> configure in _serviceActions)
        {
            builder.ConfigureTestServices(configure);
        }
    }
}
