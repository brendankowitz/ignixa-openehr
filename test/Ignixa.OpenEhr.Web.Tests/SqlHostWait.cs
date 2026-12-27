// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ignixa.OpenEhr.Web.Tests;

internal static class SqlHostWait
{
    private static readonly string AuthorityCategory = typeof(OpenEhrServerModule.SqlAuthorityService).FullName!.Replace('+', '.');
    private static readonly string[] AuthorityMessages =
    [
        "SQL template authority held by another instance.",
        "SQL template authority is unavailable; acquisition will retry.",
        "SQL template protection reconciliation is unavailable; it will retry.",
        "SQL template authority was lost; admission is closed and the host is stopping.",
        "SQL template authority initialization failed; the host is stopping.",
        "SQL template authority release was not confirmed after drain.",
    ];

    internal static async Task ObserveAsync(WebFactory factory, string connectionString, Func<CancellationToken, Task> wait)
    {
        IServiceProvider services = factory.Services;
        var authority = services.GetRequiredService<SqlTemplateAuthority>();
        CancellationToken stopping = services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var origin = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration = stopping.IsCancellationRequested ? default : stopping.Register(() =>
        {
            var trace = new StackTrace(fNeedFileInfo: false);
            // Cancellation can race registration and invoke this callback on the registering thread.
            if (!trace.GetFrames().Any(frame => frame.GetMethod()?.DeclaringType == typeof(CancellationToken)))
            {
                origin.TrySetResult(trace.ToString());
            }
        });

        try
        {
            stopping.ThrowIfCancellationRequested();
            await wait(stopping);
        }
        catch (Exception exception) when (stopping.IsCancellationRequested || exception is ObjectDisposedException)
        {
            string host = stopping.IsCancellationRequested
                ? "ApplicationStopping fired."
                : "The wait encountered a disposed object; ApplicationStopping was not observed.";
            string stack = origin.Task.IsCompletedSuccessfully
                ? await origin.Task
                : "Shutdown origin not captured.";
            string authorityState = $"IsHeld={authority.IsHeld}, Lost={authority.Lost.IsCompleted}";
            string lease = await ReadLeaseAsync(connectionString);
            string events = string.Join(Environment.NewLine, factory.Logs.Entries
                .Where(entry => entry.Category == AuthorityCategory
                    && AuthorityMessages.Contains(entry.Message, StringComparer.Ordinal))
                .TakeLast(5)
                .Select(entry => $"Event {entry.EventId.Id}: {entry.Message}"));
            throw new InvalidOperationException(
                $"SQL host wait failed ({exception.GetType().Name}). {host}\n{stack}\n"
                + $"Authority: {authorityState}. Lease: {lease}.\n"
                + $"Recent authority events:\n{(events.Length == 0 ? "(none)" : events)}",
                exception);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "A best-effort diagnostic snapshot must never replace the original test failure.")]
    private static async Task<string> ReadLeaseAsync(string connectionString)
    {
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(deadline.Token);
            await using SqlCommand command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT Generation, CAST(IIF(OwnerId IS NULL, 0, 1) AS bit),
                    CAST(IIF(LeaseExpiresUtc > SYSUTCDATETIME(), 1, 0) AS bit)
                FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1;
                """;
            await using SqlDataReader reader = await command.ExecuteReaderAsync(deadline.Token);
            return await reader.ReadAsync(deadline.Token)
                ? $"generation={reader.GetInt64(0)}, owner present={reader.GetBoolean(1)}, unexpired={reader.GetBoolean(2)}"
                : "no row";
        }
        catch (Exception exception)
        {
            return $"snapshot unavailable ({exception.GetType().Name})";
        }
    }
}
