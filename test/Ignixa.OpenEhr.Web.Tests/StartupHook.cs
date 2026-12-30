// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;

/// <summary>
/// Runs in the child process of <see cref="Ignixa.OpenEhr.Web.Tests.TraceRedactionTests"/>: the runtime calls it (its name
/// and signature are fixed) before the server's entry point, as it calls a monitoring agent's hook. It sends one request,
/// prints its span and ends the process. It can use only what the server ships with, so no test library.
/// </summary>
internal static class StartupHook
{
    public static void Initialize()
    {
        PrintOutboundSpanAsync().GetAwaiter().GetResult();
        Environment.Exit(0);
    }

    private static async Task PrintOutboundSpanAsync()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => Console.WriteLine($"span {activity.DisplayName} {string.Join(' ', activity.TagObjects)}"),
        };
        ActivitySource.AddActivityListener(listener);

        using var handler = new SocketsHttpHandler { UseProxy = false };
        using var client = new HttpClient(handler);
        try
        {
            using HttpResponseMessage response = await client.GetAsync("http://127.0.0.1:1/ehr?subject_id=Zq7Subject");
        }
        catch (HttpRequestException)
        {
            // Expected: nothing listens on the port, and the span is written all the same.
        }
    }
}
