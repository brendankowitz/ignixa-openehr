// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

// The SQL host probes the schema ledger after ApplicationStarted and before any authority, bootstrap or sync work. The
// probe is replaced by a recorded fake here, so none of these tests needs a SQL Server: while the fake reports anything
// but a compatible ledger the host must not touch the database at all.
public sealed class SqlSchemaReadinessTests
{
    private const string Unreachable =
        "Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;Integrated Security=true;Encrypt=True;Connect Timeout=1";
    private const string Generic = "SQL storage is not ready.";
    private const string AuthorityUnavailable = "SQL template authority is unavailable; acquisition will retry.";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    public static TheoryData<SchemaProbeStatus, string, string> NotCompatible => new()
    {
        {
            SchemaProbeStatus.Unavailable,
            "SQL storage is not ready: the database is unreachable.",
            "SQL schema probe could not reach the database; it will retry."
        },
        {
            SchemaProbeStatus.LedgerMissing,
            "SQL storage is not ready: the schema ledger dbo.SchemaVersion does not exist.",
            "SQL schema ledger dbo.SchemaVersion does not exist; deploy the schema out of band; the probe will retry."
        },
        {
            SchemaProbeStatus.LedgerEmpty,
            "SQL storage is not ready: the schema ledger dbo.SchemaVersion is empty.",
            "SQL schema ledger dbo.SchemaVersion is empty; deploy the schema out of band; the probe will retry."
        },
        {
            SchemaProbeStatus.LedgerTooOld,
            "SQL storage is not ready: the schema is older than this server requires.",
            $"SQL schema is at version {SchemaDeployer.LatestVersion - 1}, older than the required version {SchemaDeployer.LatestVersion}; upgrade it out of band; the probe will retry."
        },
        {
            SchemaProbeStatus.LedgerLacksRequiredVersion,
            "SQL storage is not ready: the schema ledger dbo.SchemaVersion does not record the version this server requires.",
            $"SQL schema ledger dbo.SchemaVersion is at version {SchemaDeployer.LatestVersion + 1} but does not record the required version {SchemaDeployer.LatestVersion}; reconcile the schema out of band; the probe will retry."
        },
        {
            SchemaProbeStatus.Unreadable,
            "SQL storage is not ready: the schema ledger dbo.SchemaVersion cannot be read; the runtime login needs SELECT on it.",
            "SQL schema ledger dbo.SchemaVersion cannot be read; grant the runtime login SELECT on it; the probe will retry."
        },
    };

    [Theory]
    [MemberData(nameof(NotCompatible))]
    public async Task GivenASchemaThatIsNotCompatible_WhenTheHostRuns_ThenItStaysLiveWithAFixedCachedReasonAndTouchesNothingElse(
        SchemaProbeStatus status, string reason, string logged)
    {
        var probe = new FakeProbe(Result(status));
        await using WebFactory factory = SqlHost(probe);
        using HttpClient client = factory.CreateClient();
        await probe.WaitForCallsAsync(2);

        using HttpResponseMessage live = await client.GetAsync("/health/live");
        using HttpResponseMessage ready = await client.GetAsync("/health/ready");
        using HttpResponseMessage api = await client.GetAsync("/openehr/v1/ehr");

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (ready.Headers.RetryAfter?.Delta).ShouldBe(TimeSpan.FromSeconds(1));
        (await MessageAsync(ready)).ShouldBe(reason);
        api.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (api.Headers.RetryAfter?.Delta).ShouldBe(TimeSpan.FromSeconds(1));
        (await MessageAsync(api)).ShouldBe(Generic);
        factory.Logs.Entries.Where(entry => entry.Message == logged).ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message == AuthorityUnavailable);
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.StartsWith("FHIR Connect bootstrap", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivenTheProbeHangs_WhenTheHostRuns_ThenTheAttemptIsBoundedAndTreatedAsUnavailable()
    {
        var probe = new FakeProbe(Result(SchemaProbeStatus.Compatible)) { Hang = true };
        await using WebFactory factory = SqlHost(probe);
        using HttpClient client = factory.CreateClient();

        (await factory.Logs.WaitForAsync(
            entry => entry.Message == "SQL schema probe could not reach the database; it will retry.", 1, Deadline)).ShouldBe(1);

        using HttpResponseMessage ready = await client.GetAsync("/health/ready");
        (await MessageAsync(ready)).ShouldBe("SQL storage is not ready: the database is unreachable.");
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message == AuthorityUnavailable);
    }

    [Fact]
    public async Task GivenASchemaThatBecomesCompatible_WhenTheProbeRetries_ThenAuthorityIsFirstTouchedAfterwardsAndTheReasonIsGeneric()
    {
        var probe = new FakeProbe(Result(SchemaProbeStatus.LedgerTooOld));
        await using WebFactory factory = SqlHost(probe);
        using HttpClient client = factory.CreateClient();
        await probe.WaitForCallsAsync(2);
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message == AuthorityUnavailable);

        probe.Result = Result(SchemaProbeStatus.Compatible, SchemaDeployer.LatestVersion);

        (await factory.Logs.WaitForAsync(entry => entry.Message == AuthorityUnavailable, 1, Deadline)).ShouldBe(1);
        using HttpResponseMessage ready = await client.GetAsync("/health/ready");
        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await MessageAsync(ready)).ShouldBe(Generic);
        int calls = probe.Calls;
        await Task.Delay(TimeSpan.FromMilliseconds(1500));
        probe.Calls.ShouldBe(calls, "a compatible schema is probed once, not on a timer");
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains("newer than the required version", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivenANewerCompatibleLedger_WhenTheHostRuns_ThenBothVersionsAreLoggedOnce()
    {
        var probe = new FakeProbe(Result(SchemaProbeStatus.Compatible, SchemaDeployer.LatestVersion + 2));
        await using WebFactory factory = SqlHost(probe);
        using HttpClient client = factory.CreateClient();

        (await factory.Logs.WaitForAsync(entry => entry.Message == AuthorityUnavailable, 1, Deadline)).ShouldBe(1);
        await Task.Delay(TimeSpan.FromMilliseconds(1500));

        string expected = $"SQL schema is at version {SchemaDeployer.LatestVersion + 2}, newer than the required version "
            + $"{SchemaDeployer.LatestVersion}; it is accepted because the required version is present.";
        RecordedLogEntry entry = factory.Logs.Entries.Where(entry => entry.Message == expected).ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Information);
    }

    [Fact]
    public async Task GivenTheDefaultMode_WhenTheHostRuns_ThenNoDeploymentServiceExistsAndTheProbeWaitsForApplicationStarted()
    {
        var probe = new FakeProbe(Result(SchemaProbeStatus.LedgerMissing));
        await using WebFactory factory = SqlHost(probe);
        using HttpClient client = factory.CreateClient();
        await probe.WaitForCallsAsync(1);

        factory.Services.GetServices<IHostedService>().OfType<SqlServerSchemaDeploymentService>().ShouldBeEmpty();
        probe.StartedAtEachCall.ShouldAllBe(started => started);
        probe.Events.ShouldAllBe(entry => entry == "probe");
    }

    [Fact]
    public async Task GivenApplySchemaOnStartup_WhenTheHostStarts_ThenDeploymentCompletesBeforeTheFirstProbe()
    {
        var probe = new FakeProbe(Result(SchemaProbeStatus.Compatible, SchemaDeployer.LatestVersion));
        await using WebFactory factory = SqlHost(probe, applySchema: true)
            .WithContainer(builder => builder.RegisterInstance<SchemaDeployment>(async (_, cancellationToken) =>
            {
                probe.Events.Enqueue("deploy-start");
                await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);
                probe.Events.Enqueue("deploy-end");
            }));
        using HttpClient client = factory.CreateClient();
        await probe.WaitForCallsAsync(1);

        probe.Events.Take(3).ShouldBe(["deploy-start", "deploy-end", "probe"]);
        probe.StartedAtEachCall.ShouldAllBe(started => started);
    }

    [Fact]
    public void GivenApplySchemaOnStartupAndDeploymentFails_WhenTheHostStarts_ThenTheHostFailsAndNeverProbes()
    {
        var probe = new FakeProbe(Result(SchemaProbeStatus.Compatible, SchemaDeployer.LatestVersion));
        using WebFactory factory = SqlHost(probe, applySchema: true)
            .WithContainer(builder => builder.RegisterInstance<SchemaDeployment>((_, _) => throw new InvalidOperationException("deploy failed")));

        factory.StartupFailure().ShouldContain("InvalidOperationException");

        probe.Calls.ShouldBe(0);
    }

    private static SchemaProbeResult Result(SchemaProbeStatus status, int? ledger = null) => new(
        status,
        SchemaDeployer.LatestVersion,
        ledger ?? status switch
        {
            SchemaProbeStatus.LedgerTooOld => SchemaDeployer.LatestVersion - 1,
            SchemaProbeStatus.LedgerLacksRequiredVersion => SchemaDeployer.LatestVersion + 1,
            _ => null,
        });

    private static WebFactory SqlHost(FakeProbe probe, bool applySchema = false) => new WebFactory()
        .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
        .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
        .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", Unreachable)
        .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", applySchema ? "true" : "false")
        .WithContainer(probe.Register);

    private static async Task<string?> MessageAsync(HttpResponseMessage response)
    {
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("message").GetString();
    }

    private sealed class FakeProbe(SchemaProbeResult initial)
    {
        private int _calls;
        private SchemaProbeResult _result = initial;

        public ConcurrentQueue<string> Events { get; } = new();

        public ConcurrentQueue<bool> StartedAtEachCall { get; } = new();

        public bool Hang { get; init; }

        public int Calls => Volatile.Read(ref _calls);

        public SchemaProbeResult Result
        {
            get => Volatile.Read(ref _result);
            set => Volatile.Write(ref _result, value);
        }

        public void Register(ContainerBuilder builder) =>
            builder.Register<SqlSchemaProbe>(context =>
            {
                IHostApplicationLifetime lifetime = context.Resolve<IHostApplicationLifetime>();
                return async cancellationToken =>
                {
                    StartedAtEachCall.Enqueue(lifetime.ApplicationStarted.IsCancellationRequested);
                    Events.Enqueue("probe");
                    Interlocked.Increment(ref _calls);
                    if (Hang)
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    }

                    return Result;
                };
            }).SingleInstance();

        public async Task WaitForCallsAsync(int count)
        {
            using var deadline = new CancellationTokenSource(Deadline);
            while (Calls < count)
            {
                await Task.Delay(20, deadline.Token);
            }
        }
    }
}
