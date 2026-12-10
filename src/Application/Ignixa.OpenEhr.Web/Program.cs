// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Autofac.Extensions.DependencyInjection;
using Ignixa.OpenEhr.Api;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Web;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// The default host does not bind Kestrel:Limits to KestrelServerOptions, so without this the MaxRequestBodySize from
// appsettings, environment variables or the command line is silently ignored; Kestrel's default applies when unset.
builder.WebHost.ConfigureKestrel((context, options) =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = context.Configuration.GetValue<long?>("Kestrel:Limits:MaxRequestBodySize") ?? options.Limits.MaxRequestBodySize;
});

builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
builder.Host.ConfigureContainer<ContainerBuilder>((context, container) =>
{
    container.RegisterModule<OpenEhrApiModule>();
    container.RegisterModule(new OpenEhrServerModule(context.Configuration));
});

builder.Services.AddOpenEhrApi(builder.Configuration);
builder.Services.AddOpenEhrServer(builder.Configuration);

OpenTelemetryBuilder telemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("Ignixa.OpenEhr"))
    .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation())
    .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation());
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    telemetry.UseOtlpExporter();
}

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

WebApplication app = builder.Build();

StartupLog.LogAuthenticationPosture(app.Logger, app.Services.GetRequiredService<IOptions<OpenEhrAuthenticationOptions>>().Value);
StartupLog.LogStoragePosture(app.Logger, app.Services.GetRequiredService<IOptions<OpenEhrStorageOptions>>().Value);

app.UseOpenEhrApi();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapOpenEhrApi();

await app.RunAsync();

// Makes the entry point visible to WebApplicationFactory<Program> in the test projects.
public partial class Program;
