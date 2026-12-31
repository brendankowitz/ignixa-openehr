// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Uses a resource so that the first failure is the one reported. With <c>await using</c>, a failure to close replaces
/// the failure that ended the work, and with it the outcome that the caller derives from that. Here a failure to clean
/// up after the work failed becomes an event of the current <see cref="Activity"/> with only its type, because its text
/// can name the server. If the work succeeded, a failure to close is thrown.
/// </summary>
internal static class FirstFailure
{
    internal const string EventName = "ignixa.openehr.sql.cleanup_failed";

    internal const string ExceptionType = "exception.type";

    /// <summary>Runs <paramref name="work"/> and then disposes <paramref name="resource"/>, whether or not the work failed.</summary>
    public static async Task<T> UseAsync<T>(IAsyncDisposable resource, Func<Task<T>> work)
    {
        T result;
        try
        {
            result = await work().ConfigureAwait(false);
        }
        catch (Exception)
        {
            try
            {
                await resource.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                Report(cleanup);
            }

            throw;
        }

        await resource.DisposeAsync().ConfigureAwait(false);
        return result;
    }

    /// <summary>Runs a step that cleans up after a failure, which must not hide that failure.</summary>
    public static void Attempt(Action cleanUp)
    {
        try
        {
            cleanUp();
        }
        catch (Exception cleanup)
        {
            Report(cleanup);
        }
    }

    private static void Report(Exception cleanup) =>
        Activity.Current?.AddEvent(new ActivityEvent(EventName, tags: new ActivityTagsCollection { [ExceptionType] = cleanup.GetType().FullName }));
}
