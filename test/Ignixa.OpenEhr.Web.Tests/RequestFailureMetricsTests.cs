// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Web.Tests;

// The Api's exception middleware hands the host no exception for a failure it handles (it writes the error body, or
// aborts the request), so hosting's request duration metric would carry no error.type of hosting's for it; for a 500,
// OpenTelemetry's ASP.NET Core instrumentation would add only the status (500). The middleware names the failure's type
// for it; never its message.
public sealed class RequestFailureMetricsTests
{
    private const string Secret = "Zq7";

    [Theory]
    [InlineData("error body written")]
    [InlineData("aborted after the response started")]
    public async Task GivenAFailureTheMiddlewareHandles_WhenTheRequestEnds_ThenTheRequestDurationNamesItsTypeOnly(string outcome)
    {
        int writes = 0;
        await using WebFactory factory = new WebFactory()
            .WithServices(services => services.AddSingleton<IStartupFilter>(new ResponseBodyInterceptor(async (_, body, buffer) =>
            {
                // The endpoint's first write fails, after sending one byte when the response is to have started; any later
                // write (the error body) goes through.
                if (Interlocked.Increment(ref writes) > 1)
                {
                    await body.WriteAsync(buffer);
                    return;
                }

                if (outcome != "error body written")
                {
                    await body.WriteAsync(buffer[..1]);
                    await body.FlushAsync();
                }

                throw new InvalidOperationException(@"Could not read C:\Secret\Zq7Path\patient.json.", new IOException("Zq7 inner"));
            })));
        using HttpClient client = factory.CreateClient();
        IMeterFactory meters = factory.Services.GetRequiredService<IMeterFactory>();
        ConcurrentQueue<KeyValuePair<string, object?>[]> measurements = new();
        using MeterListener listener = new()
        {
            InstrumentPublished = (instrument, subscriber) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, meters)
                    && instrument.Meter.Name == "Microsoft.AspNetCore.Hosting"
                    && instrument.Name == "http.server.request.duration")
                {
                    subscriber.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) => measurements.Enqueue(tags.ToArray()));
        listener.Start();

        _ = await Record.ExceptionAsync(async () =>
        {
            using HttpResponseMessage response = await client.GetAsync("/health/live");
            await response.Content.ReadAsStringAsync();
        });

        KeyValuePair<string, object?>[] tags = await SingleMeasurementAsync(measurements);
        tags.Where(tag => tag.Key == "error.type").Select(tag => tag.Value).ShouldBe(["System.InvalidOperationException"]);
        tags.Where(tag => tag.Value?.ToString()?.Contains(Secret, StringComparison.OrdinalIgnoreCase) == true).ShouldBeEmpty();
    }

    // The host records the request's duration as the request ends, which can be after the client has its response.
    private static async Task<KeyValuePair<string, object?>[]> SingleMeasurementAsync(ConcurrentQueue<KeyValuePair<string, object?>[]> measurements)
    {
        long deadline = Environment.TickCount64 + 30_000;
        while (measurements.IsEmpty && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10);
        }

        return measurements.ShouldHaveSingleItem();
    }
}
