// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

public sealed class SqlServerRcsiDiagnosticServiceTests
{
    private const string ConnectionString = "Server=unused.invalid;Database=openehr;User ID=test;Password=Zq7Secret";
    private static readonly string Category = typeof(SqlServerRcsiDiagnosticService).FullName!;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task GivenRcsiOff_WhenStartedTwice_ThenWarnsExactlyOnce()
    {
        List<string> probes = [];
        await using WebFactory factory = SqlServer((connectionString, _) =>
        {
            probes.Add(connectionString);
            return Task.FromResult<bool?>(false);
        });

        BackgroundService service = Diagnostic(factory);
        await service.ExecuteTask!.WaitAsync(Timeout);
        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(Timeout);

        probes.ShouldHaveSingleItem().ShouldBe(ConnectionString);
        RecordedLogEntry warning = factory.Logs.Entries.Where(entry => entry.Category == Category).ShouldHaveSingleItem();
        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldBe("population AQL index disabled: RCSI off");
        warning.Exception.ShouldBeNull();
        warning.Texts.ShouldNotContain(text => text.Contains("Zq7Secret", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task GivenRcsiOnOrUnknown_WhenHostStarts_ThenDoesNotWarn(bool? enabled)
    {
        await using WebFactory factory = SqlServer((_, _) => Task.FromResult(enabled));

        await Diagnostic(factory).ExecuteTask!.WaitAsync(Timeout);

        factory.Logs.Entries.ShouldNotContain(entry => entry.Category == Category && entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task GivenAFailingProbe_WhenHostStarts_ThenItServesRequestsWithoutWaitingOrLeakingTheFailure()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using WebFactory factory = SqlServer((_, cancellationToken) =>
        {
            started.SetResult();
            return result.Task.WaitAsync(Timeout, cancellationToken);
        }).WithSetting($"Logging:LogLevel:{Category}", "Debug");
        using HttpClient client = factory.CreateClient();
        BackgroundService service = Diagnostic(factory);
        await started.Task.WaitAsync(Timeout);
        service.ExecuteTask!.IsCompleted.ShouldBeFalse();

        result.SetException(SqlFailures.Create("Zq7Secret", 18456));
        await service.ExecuteTask.WaitAsync(Timeout);
        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.IsSuccessStatusCode.ShouldBeTrue();
        RecordedLogEntry failure = factory.Logs.Entries.Where(entry => entry.Category == Category).ShouldHaveSingleItem();
        failure.Level.ShouldBe(LogLevel.Warning);
        failure.Message.ShouldBe("The SQL Server RCSI diagnostic failed.");
        failure.Exception.ShouldBeNull();
        factory.Logs.Entries.SelectMany(entry => entry.Texts).ShouldNotContain(text =>
            text.Contains("Zq7Secret", StringComparison.Ordinal) || text.Contains(SqlFailures.Server, StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivenInMemoryStorage_WhenHostStarts_ThenNoSqlDiagnosticRuns()
    {
        await using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Storage:Provider", "InMemory");

        factory.Services.GetServices<IHostedService>().OfType<SqlServerRcsiDiagnosticService>().ShouldBeEmpty();
    }

    private static SqlServerRcsiDiagnosticService Diagnostic(WebFactory factory) =>
        factory.Services.GetServices<IHostedService>().OfType<SqlServerRcsiDiagnosticService>().ShouldHaveSingleItem();

    private static WebFactory SqlServer(Func<string, CancellationToken, Task<bool?>> probe) => new WebFactory()
        .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
        .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", ConnectionString)
        .WithContainer(builder => builder.RegisterInstance(probe));
}
