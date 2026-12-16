// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Web.Composition;
using Medino;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// A <see cref="FhirSyncHostedService"/> over sync tenants of the test's choosing, with a clock the test moves
/// (<see cref="Time"/>), a host lifetime the test starts (<see cref="SignalStarted"/>), a log recorder, and a mediator that
/// answers every <see cref="RunFhirSyncCommand"/> with <see cref="Run"/> (one mediator per DI scope, counted in
/// <see cref="Scopes"/>) and records the tenant of each run it is sent in <see cref="Runs"/>.
/// </summary>
internal sealed class FhirSyncJobHarness : IAsyncDisposable
{
    public const string SourceBaseUrl = "https://fhir.example.org/r4";

    public static readonly DateTimeOffset Epoch = new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);

    private readonly CancellationTokenSource _started = new();
    private readonly ServiceProvider _services;
    private readonly ILoggerFactory _loggerFactory;
    private int _scopes;

    public FhirSyncJobHarness(params FhirSyncTenantOptions[] tenants)
        : this(extraLog: null, tenants)
    {
    }

    /// <summary>A harness whose service also logs to <paramref name="extraLog"/> (a provider that fails, say).</summary>
    public FhirSyncJobHarness(ILoggerProvider? extraLog, params FhirSyncTenantOptions[] tenants)
    {
        var integration = new FhirIntegrationOptions();
        var sync = new FhirSyncOptions();
        foreach (FhirSyncTenantOptions tenant in tenants)
        {
            integration.Tenants.Add(new FhirIntegrationTenantOptions { TenantId = tenant.TenantId, SourceBaseUrl = SourceBaseUrl });
            sync.Tenants.Add(tenant);
        }

        _services = new ServiceCollection()
            .AddScoped<IMediator>(_ =>
            {
                Interlocked.Increment(ref _scopes);
                return new RunMediator(this);
            })
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _loggerFactory = LoggerFactory.Create(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs);
            if (extraLog is not null)
            {
                logging.AddProvider(extraLog);
            }
        });
        Service = new FhirSyncHostedService(
            new FhirSyncSettings(sync, new FhirIntegrationSettings(integration)),
            _services.GetRequiredService<IServiceScopeFactory>(),
            new Lifetime(_started.Token),
            Time,
            DatabaseErrors,
            _loggerFactory.CreateLogger<FhirSyncHostedService>());
    }

    public ManualTimeProvider Time { get; } = new(Epoch);

    public RecordingLoggerProvider Logs { get; } = new();

    public IDatabaseErrorDescriber DatabaseErrors { get; } = NSubstitute.Substitute.For<IDatabaseErrorDescriber>();

    public FhirSyncHostedService Service { get; }

    /// <summary>Gets the tenant of every run the mediator was sent, in the order they were sent.</summary>
    public ConcurrentQueue<int> Runs { get; } = new();

    /// <summary>Gets how many DI scopes resolved a mediator.</summary>
    public int Scopes => Volatile.Read(ref _scopes);

    /// <summary>Gets or sets how the mediator answers a run; by default a completed run of the command's tenant.</summary>
    public Func<RunFhirSyncCommand, CancellationToken, Task<OpenEhrResult<FhirSyncRunView>>> Run { get; set; } =
        (command, _) => Task.FromResult<OpenEhrResult<FhirSyncRunView>>(Completed(command.TenantId.Value));

    /// <summary>A sync tenant of the FHIR integration's tenant <paramref name="tenantId"/>.</summary>
    public static FhirSyncTenantOptions Tenant(int tenantId, TimeSpan? interval = null, bool enabled = true) => new()
    {
        TenantId = tenantId,
        Enabled = enabled,
        Interval = interval ?? TimeSpan.FromMinutes(1),
        InitialStart = Epoch.AddDays(-1),
        TemplateId = "Blood Pressure",
    };

    public static FhirSyncRunView Completed(int tenantId) => new(
        new TenantId(tenantId),
        FhirSyncRunOutcome.Completed,
        new FhirSyncWindow(Epoch.AddMinutes(-5), Epoch.AddSeconds(-30)),
        2,
        new FhirSyncCounts(1, 2, 3, 4, 5, 6, 7, 8, 9),
        CheckpointAdvanced: true,
        Reason: null);

    public void SignalStarted() => _started.Cancel();

    /// <summary>Waits, up to five seconds, until the mediator was sent at least <paramref name="count"/> runs.</summary>
    public async Task WaitForRunsAsync(int count)
    {
        long deadline = Environment.TickCount64 + 5000;
        while (Runs.Count < count)
        {
            if (Environment.TickCount64 > deadline)
            {
                throw new TimeoutException($"Expected {count} runs, saw {Runs.Count}.");
            }

            await Task.Delay(5);
        }
    }

    /// <summary>The entries the service logged.</summary>
    public IReadOnlyList<RecordedLogEntry> ServiceLogs() =>
        [.. Logs.Entries.Where(entry => entry.Category == typeof(FhirSyncHostedService).FullName)];

    public async ValueTask DisposeAsync()
    {
        await Service.StopAsync(CancellationToken.None);
        Service.Dispose();
        await _services.DisposeAsync();
        _loggerFactory.Dispose();
        _started.Dispose();
    }

    private sealed class RunMediator(FhirSyncJobHarness harness) : IMediator
    {
        public Task SendAsync<TCommand>(TCommand command, CancellationToken cancellationToken)
            where TCommand : ICommand =>
            throw new InvalidOperationException("The sync job sends RunFhirSyncCommand only.");

        public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
        {
            var command = (RunFhirSyncCommand)(object)request;
            harness.Runs.Enqueue(command.TenantId.Value);
            return (Task<TResponse>)(object)harness.Run(command, cancellationToken);
        }

        public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
            where TNotification : INotification =>
            throw new InvalidOperationException("The sync job publishes nothing.");
    }

    private sealed class Lifetime(CancellationToken started) : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => started;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
