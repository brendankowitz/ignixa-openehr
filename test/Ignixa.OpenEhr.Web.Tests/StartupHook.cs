// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The child process of <see cref="TraceRedactionTests"/>. .NET reads its redaction setting once per process, so the test
/// needs a process of its own; the runtime calls this hook (its name and signature are fixed) in a process started with
/// <c>DOTNET_STARTUP_HOOKS</c> naming this assembly. It starts the real host, sends one request and prints its span.
/// </summary>
internal static class StartupHook
{
    public static void Initialize() => PrintOutboundSpanAsync().GetAwaiter().GetResult();

    private static async Task PrintOutboundSpanAsync()
    {
        await using WebFactory factory = new();
        using HttpClient server = factory.CreateClient();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => Console.WriteLine($"span {activity.DisplayName} {string.Join(' ', activity.TagObjects)}"),
        };
        ActivitySource.AddActivityListener(listener);

        // Nothing listens on the port: the span is written all the same.
        using var handler = new SocketsHttpHandler { UseProxy = false };
        using var client = new HttpClient(handler);
        await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync("http://127.0.0.1:1/ehr?subject_id=Zq7Subject"));
    }
}
