// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Autofac.Extensions.DependencyInjection;
using Ignixa.OpenEhr.Api;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Web;
using Ignixa.OpenEhr.Web.Composition;
using Ignixa.OpenEhr.Web.Logging;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// From .NET 11 hosting writes OpenTelemetry's HTTP tags on the request's activity itself, and for a 5xx replaces the
// error.type the Api's exception middleware set with the status, losing the failure's type. The OpenTelemetry
// instrumentation registered below writes the same tags, keeps an error.type that is there and redacts url.query, so it
// stays their only writer. Set before the host is built.
AppContext.SetSwitch("Microsoft.AspNetCore.Hosting.SuppressActivityOpenTelemetryData", true);

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// The default host does not bind Kestrel:Limits to KestrelServerOptions (only endpoints and certificates are read from
// Kestrel), so without this every limit in appsettings, environment variables or the command line is silently ignored.
// The whole section is bound: MaxRequestBodySize (appsettings sets the body limit), header and HTTP/2 limits alike; a
// limit that is not configured keeps Kestrel's default.
builder.WebHost.ConfigureKestrel((context, options) =>
{
    options.AddServerHeader = false;
    context.Configuration.GetSection("Kestrel:Limits").Bind(options.Limits);
});

builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());

// Framework request logs carry the request URI, and query strings here carry patient and query data. The logger factory
// redacts it in the framework categories that log it (Logging/LogRedaction) before any level filter or provider sees an
// event; levels are configuration, the factory is not, so no setting can turn the redaction off.
builder.Services.Replace(ServiceDescriptor.Singleton<ILoggerFactory, RequestDataRedactingLoggerFactory>());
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
    .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddMeter(FhirSyncMetrics.MeterName));
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    telemetry.UseOtlpExporter();
}

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

WebApplication app = builder.Build();

// Query strings carry patient data, so OpenTelemetry's settings to stop redacting them in traces have no effect here. The
// last source wins and every other one is in place by now; the instrumentation reads the values when the host starts.
builder.Configuration.AddInMemoryCollection(
[
    new("OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION", "false"),
    new("OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION", "false"),
]);

// Validates every ValidateOnStart option now. Left to RunAsync, a failure there disposes the host, and
// WebApplicationFactory, which starts the built host on its own thread while this entry point runs on, can then fail
// resolving from the disposed host instead of reporting the validation error.
await app.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

StartupLog.LogAuthenticationPosture(app.Logger, app.Services.GetRequiredService<IOptions<OpenEhrAuthenticationOptions>>().Value);
StartupLog.LogStoragePosture(app.Logger, app.Services.GetRequiredService<IOptions<OpenEhrStorageOptions>>().Value);
int purgeKeyCount = app.Services.GetService<ConfiguredPurgeKeys>()?.Count ?? 0;
StartupLog.PurgeKeyPosture(app.Logger, purgeKeyCount != 0, purgeKeyCount);

if (app.Services.GetService<OpenEhrServerModule.SqlAuthorityService>() is { } sqlAuthority)
{
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.Equals("/health/live", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        if (sqlAuthority.TryAdmit())
        {
            try
            {
                await next(context);
            }
            finally
            {
                sqlAuthority.EndRequest();
            }

            return;
        }

        // The gate refuses before routing, so no endpoint policy applies: the refused path may carry patient data.
        context.Response.Headers.CacheControl = "no-store";
        await OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.ServiceUnavailable(
                context.Request.Path.Equals("/health/ready", StringComparison.OrdinalIgnoreCase)
                    ? sqlAuthority.NotReadyReason
                    : "SQL storage is not ready."),
            OpenEhrProblemContext.None).ExecuteAsync(context);
    });
}

app.UseOpenEhrApi();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapOpenEhrApi();

// A startup failure leaves the entry point unhandled, on purpose: an in-process host (WebApplicationFactory) takes a
// normal return from it for a successful start, so catching it and returning an exit code would hide the failure there.
// The runtime's report on stderr then names this file and line (Api README, "Startup failures").
await app.RunAsync();

// Makes the entry point visible to WebApplicationFactory<Program> in the test projects.
public partial class Program;
