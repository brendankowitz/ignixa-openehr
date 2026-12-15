// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Bootstraps FHIR Connect for every tenant of <see cref="FhirIntegrationSettings.Tenants"/> when the host starts, one
/// <see cref="BootstrapFhirConnectCommand"/> per tenant, in turn.
/// </summary>
/// <remarks>
/// It runs in <see cref="StartingAsync"/>, which the host awaits for every lifecycle service before it starts any hosted
/// service, the web server among them: no request is served before every engine is installed.
/// <see cref="OpenEhrServerModule"/> registers it after the SQL Server schema deployment and
/// <see cref="OpenEhrServerServiceCollectionExtensions.AddOpenEhrServer"/> makes the host start its services one after
/// another in registration order (<see cref="HostOptions.ServicesStartConcurrently"/> false, whatever the configuration
/// says), so the templates it provisions find the schema in place. The token is the host's start token. A problem for any tenant
/// fails startup (fail fast) with an <see cref="InvalidOperationException"/> naming the tenant and the problem's fixed
/// text: the bootstrap's messages name files only relative to the tenant's folder and never quote a file or the
/// bootstrap path. No tenants: nothing is sent.
/// <para>
/// An exception from the bootstrap (the store, the file system, the container) also fails startup, but its text never
/// reaches a log: its messages and inner exceptions can carry operational paths or, from a database, the server or
/// login, and the host logs the exception a lifecycle service throws ("Hosting failed to start") with all of them. It
/// is logged as a fixed message with the tenant, the type of every exception in its chain and either its stack frames
/// as method signatures or, for a database failure, its error numbers (<see cref="ExceptionDescription"/>, as the Api's
/// exception middleware and <see cref="SqlServerSchemaDeploymentService"/> describe a failure), and replaced by an
/// <see cref="InvalidOperationException"/> with a fixed message and no inner exception. A cancellation of the start
/// token surfaces as itself.
/// </para>
/// </remarks>
internal sealed partial class FhirConnectBootstrapService(
    FhirIntegrationSettings settings,
    IServiceScopeFactory scopes,
    IDatabaseErrorDescriber databaseErrors,
    ILogger<FhirConnectBootstrapService> logger) : IHostedLifecycleService
{
    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The bootstrap of a tenant returned a problem or failed.</exception>
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        if (settings.Tenants.Count == 0)
        {
            return;
        }

        foreach (FhirIntegrationTenant tenant in settings.Tenants.OrderBy(tenant => tenant.TenantId.Value))
        {
            OpenEhrResult<FhirConnectBootstrapView> result = await BootstrapAsync(tenant.TenantId.Value, cancellationToken);
            if (!result.IsSuccess)
            {
                throw new InvalidOperationException($"{Failed(tenant.TenantId.Value)} {Describe(result.Problem)}");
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

    private static string Failed(int tenantId) =>
        string.Create(CultureInfo.InvariantCulture, $"FHIR Connect bootstrap of tenant {tenantId} failed; the host will not start.");

    // One scope per tenant, created and disposed inside the handler: a scoped service that throws when it is disposed is
    // a bootstrap failure like any other, and cannot replace the fixed exception from a finally block outside it.
    private async Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapAsync(int tenantId, CancellationToken cancellationToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();

            return await scope.ServiceProvider.GetRequiredService<IMediator>()
                .SendAsync(new BootstrapFhirConnectCommand(new TenantId(tenantId)), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (ExceptionDescription.InvolvesDatabase(exception))
            {
                DatabaseFailure(
                    logger, tenantId, ExceptionDescription.TypeNames(exception), ExceptionDescription.DatabaseErrorNumbers(exception, databaseErrors));
            }
            else
            {
                Failure(logger, tenantId, ExceptionDescription.TypeNames(exception), ExceptionDescription.StackFrames(exception));
            }

            throw new InvalidOperationException(Failed(tenantId));
        }
    }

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

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Error,
        Message = "FHIR Connect bootstrap of tenant {TenantId} failed; the host will not start. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}")]
    private static partial void Failure(ILogger logger, int tenantId, string exceptionTypes, string stackFrames);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "FHIR Connect bootstrap of tenant {TenantId} failed; the host will not start. Exception types: {ExceptionTypes}. Database error numbers: {DatabaseErrorNumbers}.")]
    private static partial void DatabaseFailure(ILogger logger, int tenantId, string exceptionTypes, string databaseErrorNumbers);
}
