// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Medino;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Bootstraps FHIR Connect for every tenant of <see cref="FhirIntegrationSettings.Tenants"/> when the host starts, one
/// <see cref="BootstrapFhirConnectCommand"/> per tenant, in turn.
/// </summary>
/// <remarks>
/// It runs in <see cref="StartingAsync"/>, which the host awaits for every lifecycle service, one after another in
/// registration order, before it starts any hosted service, the web server among them: no request is served before
/// every engine is installed. <see cref="OpenEhrServerModule"/> registers it after the SQL Server schema deployment, so
/// the templates it provisions find the schema in place. The token is the host's start token. A problem for any tenant
/// fails startup (fail fast) with an <see cref="InvalidOperationException"/> naming the tenant and the problem's fixed
/// text: the bootstrap's messages name files only relative to the tenant's folder and never quote a file or the
/// bootstrap path. No tenants: nothing is sent.
/// </remarks>
internal sealed partial class FhirConnectBootstrapService(
    FhirIntegrationSettings settings,
    IServiceScopeFactory scopes,
    ILogger<FhirConnectBootstrapService> logger) : IHostedLifecycleService
{
    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The bootstrap of a tenant returned a problem.</exception>
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        if (settings.Tenants.Count == 0)
        {
            return;
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        foreach (FhirIntegrationTenant tenant in settings.Tenants.OrderBy(tenant => tenant.TenantId.Value))
        {
            OpenEhrResult<FhirConnectBootstrapView> result =
                await mediator.SendAsync(new BootstrapFhirConnectCommand(tenant.TenantId), cancellationToken);
            if (!result.IsSuccess)
            {
                throw new InvalidOperationException(
                    $"FHIR Connect bootstrap of tenant {tenant.TenantId.Value} failed; the host will not start. {Describe(result.Problem)}");
            }

            FhirConnectBootstrapView view = result.Value;
            Bootstrapped(
                logger,
                tenant.TenantId.Value,
                view.EngineRegistered,
                view.TemplatesProvisioned,
                view.TemplatesUnchanged,
                view.MappingDocumentsLoaded,
                view.MappableTemplates,
                view.Warnings);
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // The bootstrap answers Invalid (fixed sentences) or NotSupported (a fixed message); any other kind is named by type.
    private static string Describe(OpenEhrProblem problem) => problem switch
    {
        OpenEhrProblem.Invalid invalid => string.Join(" ", invalid.Errors),
        OpenEhrProblem.NotSupported notSupported => notSupported.Message,
        _ => $"The bootstrap returned {problem.GetType().Name}.",
    };

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "FHIR Connect bootstrap of tenant {TenantId}: engine registered {EngineRegistered}, {TemplatesProvisioned} templates provisioned, {TemplatesUnchanged} unchanged, {MappingDocumentsLoaded} mapping documents loaded, {MappableTemplates} mappable templates, {Warnings} warnings.")]
    private static partial void Bootstrapped(
        ILogger logger,
        int tenantId,
        bool engineRegistered,
        int templatesProvisioned,
        int templatesUnchanged,
        int mappingDocumentsLoaded,
        int mappableTemplates,
        int warnings);
}
