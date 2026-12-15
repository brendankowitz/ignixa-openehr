// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Deploys the SQL Server schema once when the host starts, registered only when
/// <c>OpenEhr:Storage:SqlServer:ApplySchemaOnStartup</c> is true.
/// </summary>
/// <remarks>
/// It deploys in <see cref="StartingAsync"/>, which the host awaits for every lifecycle service before it starts any
/// hosted service, the web server among them: no request is served before the schema is in place. The token is the
/// host's start token, so stopping the host while it starts cancels the deployment. A failure stops the host from
/// starting without its text reaching any log: SqlClient's messages can name the server, database or user. It is logged
/// as a fixed message with the type of every exception in its chain and the error numbers of any database exception in
/// it (for a <see cref="SqlException"/>, one per SQL Server error), as <see cref="ExceptionDescription"/> describes them
/// and as the Api's exception middleware logs a database failure; it is replaced by an
/// <see cref="InvalidOperationException"/> with a fixed message and no inner exception, because the host logs the
/// exception a lifecycle service fails with ("Hosting failed to start") with its message, inner exceptions and stack.
/// That exception is never thrown, and a cancellation of the start token surfaces as a fresh cancellation of that token
/// (<see cref="StartupFailure"/>), so the stack the host logs with either names no source file of ours.
/// </remarks>
internal sealed partial class SqlServerSchemaDeploymentService(
    OpenEhrSqlServerStorageOptions options,
    SchemaDeployment deploy,
    IDatabaseErrorDescriber databaseErrors,
    ILogger<SqlServerSchemaDeploymentService> logger) : IHostedLifecycleService
{
    private const string Failed =
        "OpenEhr:Storage:SqlServer:ApplySchemaOnStartup is true and applying the SQL Server schema failed; the host will not start.";

    /// <inheritdoc />
    /// <remarks>
    /// The task is faulted with an <see cref="InvalidOperationException"/> of fixed text when the deployment failed, and
    /// canceled when the start token canceled it.
    /// </remarks>
    public Task StartingAsync(CancellationToken cancellationToken) =>
        StartupFailure.Surface(DeployAsync(cancellationToken), Failed, logger, cancellationToken);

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

    // Null when the schema is deployed; the fixed failure message, after logging the failure, when it is not.
    private async Task<string?> DeployAsync(CancellationToken cancellationToken)
    {
        Deploying(logger);
        try
        {
            await deploy(options.ConnectionString, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            DeploymentFailed(logger, ExceptionDescription.TypeNames(exception), ExceptionDescription.DatabaseErrorNumbers(exception, databaseErrors));
            return Failed;
        }

        Deployed(logger, SchemaDeployer.LatestVersion);
        return null;
    }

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
        Message = "OpenEhr:Storage:SqlServer:ApplySchemaOnStartup is true and applying the SQL Server schema failed with {ExceptionType} (SQL Server error numbers: {SqlErrorNumbers}); the host will not start.")]
    private static partial void DeploymentFailed(ILogger logger, string exceptionType, string sqlErrorNumbers);
}
