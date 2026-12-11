// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.SqlServer;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Deploys the SQL Server schema once when the host starts, registered only when
/// <c>OpenEhr:Storage:SqlServer:ApplySchemaOnStartup</c> is true.
/// </summary>
/// <remarks>
/// It deploys in <see cref="StartingAsync"/>, which the host awaits for every lifecycle service before it starts any
/// hosted service, the web server among them: no request is served before the schema is in place. The token is the
/// host's start token, so stopping the host while it starts cancels the deployment. A failure is logged (the connection
/// string never is) and rethrown, so the host does not start.
/// </remarks>
internal sealed partial class SqlServerSchemaDeploymentService(
    OpenEhrSqlServerStorageOptions options,
    SchemaDeployment deploy,
    ILogger<SqlServerSchemaDeploymentService> logger) : IHostedLifecycleService
{
    /// <inheritdoc />
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        Deploying(logger);
        try
        {
            await deploy(options.ConnectionString, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            DeploymentFailed(logger, exception);
            throw;
        }

        Deployed(logger, SchemaDeployer.LatestVersion);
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

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "OpenEhr:Storage:SqlServer:ApplySchemaOnStartup is true: applying the pending SQL Server schema migrations before the host starts.")]
    private static partial void Deploying(ILogger logger);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "The SQL Server schema is at version {SchemaVersion}.")]
    private static partial void Deployed(ILogger logger, int schemaVersion);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "OpenEhr:Storage:SqlServer:ApplySchemaOnStartup is true and applying the SQL Server schema failed; the host will not start.")]
    private static partial void DeploymentFailed(ILogger logger, Exception exception);
}
