// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Ignixa.OpenEhr.Web.Tests;

// The host's own OpenTelemetry pipeline, as Program.cs configures it (AddAspNetCoreInstrumentation): the request's
// activity, as a processor added to that pipeline receives it when it ends, and hosting's request duration. For a failure
// the Api's exception middleware handles, both name the failure's type as error.type, whether it answered 500 or aborted
// the request after the response started (where neither hosting nor OpenTelemetry adds one of its own: no exception
// leaves the pipeline and the status is 200). For a 5xx answered without a failure, the status is added, only when
// error.type is absent. Hosting's own activity tags (.NET 11), which would replace the middleware's type, are off.
public sealed class RequestFailureTracesTests
{
    private const string ErrorType = "error.type";

    [Theory]
    [InlineData("error body written", 500)]
    [InlineData("aborted after the response started", 200)]
    public async Task GivenAFailureTheMiddlewareHandles_WhenTheRequestEnds_ThenTheActivityAndTheMetricNameItsType(string outcome, int status)
    {
        int writes = 0;
        using var activities = new ActivityRecorder();
        await using WebFactory factory = new WebFactory()
            .WithServices(services => services
                .ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(activities))
                .AddSingleton<IStartupFilter>(new ResponseBodyInterceptor(async (_, body, buffer) =>
                {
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

                    throw new InvalidOperationException("Zq7 failure");
                })));
        using HttpClient client = factory.CreateClient();
        using RequestDurationRecorder durations = new(factory.Services.GetRequiredService<IMeterFactory>());

        ActivityTraceId traceId = ActivityTraceId.CreateRandom();

        _ = await Record.ExceptionAsync(async () =>
        {
            using HttpRequestMessage request = Traced(HttpMethod.Get, "/health/live", traceId);
            using HttpResponseMessage response = await client.SendAsync(request);
            await response.Content.ReadAsStringAsync();
        });

        Activity activity = await activities.SingleAsync(traceId);
        activity.GetTagItem(ErrorType).ShouldBe("System.InvalidOperationException");
        activity.Status.ShouldBe(ActivityStatusCode.Error);
        activity.GetTagItem("http.response.status_code").ShouldBe(status);
        activity.Events.ShouldBeEmpty();
        (await durations.SingleAsync()).Where(tag => tag.Key == ErrorType).Select(tag => tag.Value).ShouldBe(["System.InvalidOperationException"]);
    }

    // The FHIR Connect admin reload of a tenant without the FHIR integration answers 501 with no failure.
    [Fact]
    public async Task GivenA5xxAnsweredWithoutAFailure_WhenTheRequestEnds_ThenOpenTelemetryNamesTheStatus()
    {
        using var activities = new ActivityRecorder();
        await using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithServices(services => services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(activities)));
        using HttpClient client = factory.CreateClient();
        using RequestDurationRecorder durations = new(factory.Services.GetRequiredService<IMeterFactory>());

        ActivityTraceId traceId = ActivityTraceId.CreateRandom();
        using HttpRequestMessage request = Traced(HttpMethod.Post, "/tenant/1/admin/fhir-connect/$reload", traceId);

        using HttpResponseMessage response = await client.SendAsync(request);

        ((int)response.StatusCode).ShouldBe(501);
        Activity activity = await activities.SingleAsync(traceId);
        activity.GetTagItem(ErrorType).ShouldBe("501");
        (await durations.SingleAsync()).Where(tag => tag.Key == ErrorType).Select(tag => tag.Value).ShouldBe(["501"]);
    }

    // Query strings carry patient and query data. Hosting can tag the activity too (.NET 11, unless Program.cs's switch
    // stops it), so every tag is checked, whoever wrote it.
    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task GivenPatientDataInTheQueryString_WhenTheRequestEnds_ThenNoTagOfTheActivityCarriesIt(string redactionDisabled)
    {
        using var activities = new ActivityRecorder();
        await using WebFactory factory = new WebFactory()
            .WithAppSetting("OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION", redactionDisabled)
            .WithServices(services => services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(activities)));
        using HttpClient client = factory.CreateClient();
        ActivityTraceId traceId = ActivityTraceId.CreateRandom();
        using HttpRequestMessage request = Traced(HttpMethod.Get, "/openehr/v1/ehr?subject_id=Zq7Subject&subject_namespace=Zq7Namespace", traceId);

        using HttpResponseMessage response = await client.SendAsync(request);

        Activity activity = await activities.SingleAsync(traceId);
        activity.GetTagItem("url.path").ShouldBe("/openehr/v1/ehr");
        activity.GetTagItem("url.query").ShouldBe("?subject_id=Redacted&subject_namespace=Redacted");
        activity.DisplayName.ShouldNotContain("Zq7");
        activity.TagObjects
            .Where(tag => Convert.ToString(tag.Value, CultureInfo.InvariantCulture)!.Contains("Zq7", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    // The request continues the given trace (W3C traceparent), so its server activity is told apart from those of other
    // tests' hosts: an ActivitySource is subscribed to by name, and every host's is named Microsoft.AspNetCore.
    private static HttpRequestMessage Traced(HttpMethod method, string uri, ActivityTraceId traceId)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("traceparent", $"00-{traceId.ToHexString()}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        return request;
    }

    private sealed class ActivityRecorder : BaseProcessor<Activity>
    {
        private readonly ConcurrentQueue<Activity> _ended = new();

        public override void OnEnd(Activity data) => _ended.Enqueue(data);

        // The host ends the request's activity as the request ends, which can be after the client has its response.
        public async Task<Activity> SingleAsync(ActivityTraceId traceId)
        {
            long deadline = Environment.TickCount64 + 30_000;
            while (!_ended.Any(activity => IsRequest(activity, traceId)) && Environment.TickCount64 < deadline)
            {
                await Task.Delay(10);
            }

            return _ended.Where(activity => IsRequest(activity, traceId)).ShouldHaveSingleItem();
        }

        private static bool IsRequest(Activity activity, ActivityTraceId traceId) =>
            activity.Source.Name == "Microsoft.AspNetCore" && activity.TraceId == traceId;
    }

    private sealed class RequestDurationRecorder : IDisposable
    {
        private readonly ConcurrentQueue<KeyValuePair<string, object?>[]> _measurements = new();
        private readonly MeterListener _listener;

        public RequestDurationRecorder(IMeterFactory meters)
        {
            _listener = new MeterListener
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
            _listener.SetMeasurementEventCallback<double>((_, _, tags, _) => _measurements.Enqueue(tags.ToArray()));
            _listener.Start();
        }

        // The host records the duration as the request ends, which can be after the client has its response.
        public async Task<KeyValuePair<string, object?>[]> SingleAsync()
        {
            long deadline = Environment.TickCount64 + 30_000;
            while (_measurements.IsEmpty && Environment.TickCount64 < deadline)
            {
                await Task.Delay(10);
            }

            return _measurements.ShouldHaveSingleItem();
        }

        public void Dispose() => _listener.Dispose();
    }
}
