// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.SqlServer;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Checks RCSI once in the background so an unavailable database cannot delay or prevent host startup.
/// The executor still decides which plan to run on each query's own connection.
/// </summary>
internal sealed partial class SqlServerRcsiDiagnosticService(
    OpenEhrSqlServerStorageOptions options,
    ILogger<SqlServerRcsiDiagnosticService> logger,
    Func<string, CancellationToken, Task<bool?>>? readRcsi = null) : BackgroundService
{
    private int _started;

    /// <inheritdoc />
    public override Task StartAsync(CancellationToken cancellationToken) =>
        Interlocked.Exchange(ref _started, 1) == 0 ? base.StartAsync(cancellationToken) : Task.CompletedTask;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            bool? enabled = await (readRcsi ?? SqlServerAqlExecutor.ReadRcsiAsync)(options.ConnectionString, stoppingToken);
            if (enabled is false)
            {
                RcsiOff(logger);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped before the diagnostic completed.
        }
        catch (Exception)
        {
            // A background fault would stop the host and expose the exception text, including connection details.
            try
            {
                DiagnosticFailed(logger);
            }
            catch (Exception)
            {
                // A failing log sink cannot be allowed to stop the host either.
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "population AQL index disabled: RCSI off")]
    private static partial void RcsiOff(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "The SQL Server RCSI diagnostic failed.")]
    private static partial void DiagnosticFailed(ILogger logger);
}
