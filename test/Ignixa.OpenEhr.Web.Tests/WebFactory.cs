// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>The real Web entry point with configuration overrides, container overrides and a log recorder.</summary>
internal sealed class WebFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = [];
    private readonly Dictionary<string, string?> _appSettings = [];
    private readonly List<Action<ContainerBuilder>> _containerActions = [];
    private readonly List<Action<IServiceCollection>> _serviceActions = [];

    public RecordingLoggerProvider Logs { get; } = new();

    public WebFactory WithSetting(string key, string? value)
    {
        _settings[key] = value;

        return this;
    }

    /// <summary>Adds application configuration without the test host's host-setting-to-command-line conversion.</summary>
    public WebFactory WithAppSetting(string key, string? value)
    {
        _appSettings[key] = value;
        return this;
    }

    /// <summary>Adds service registrations as the app's own <c>ConfigureServices</c> would, before the container's.</summary>
    public WebFactory WithServices(Action<IServiceCollection> configure)
    {
        _serviceActions.Add(configure);

        return this;
    }

    /// <summary>Adds registrations that run after the host's own, so they replace its components.</summary>
    public WebFactory WithContainer(Action<ContainerBuilder> configure)
    {
        _containerActions.Add(configure);

        return this;
    }

    /// <summary>Starts the host and returns the flattened messages of the exception that stopped it.</summary>
    public string StartupFailure()
    {
        Exception exception = Should.Throw<Exception>(() => CreateClient().Dispose());

        return string.Join(Environment.NewLine, Flatten(exception).Select(e => $"{e.GetType().Name}: {e.Message}"));
    }

    public async Task<IHostApplicationLifetime> WaitForStartupServiceAsync(
        Task<IHostApplicationLifetime> entered, Task starting, CancellationToken cancellationToken)
    {
        try
        {
            await Task.WhenAny(entered, starting).WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
        catch (TimeoutException exception)
        {
            string[] events = [.. Logs.Entries.TakeLast(20).Select(entry =>
                $"{entry.Level} {entry.Category} event {entry.EventId.Id}")];
            string progress = events.Length == 0 ? "(no entries)" : string.Join(Environment.NewLine, events);
            throw new TimeoutException($"Startup service did not enter within 30 seconds. Recent host events:{Environment.NewLine}{progress}", exception);
        }

        if (entered.IsCompleted)
        {
            return await entered;
        }

        await starting;
        throw new InvalidOperationException("Host startup completed without entering the expected startup service.");
    }

    public static IEnumerable<Exception> Flatten(Exception exception)
    {
        Queue<Exception> pending = new([exception]);
        while (pending.TryDequeue(out Exception? current))
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions)
                {
                    pending.Enqueue(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                pending.Enqueue(current.InnerException);
            }
        }
    }

    public new void UseKestrel(int port) => throw new NotSupportedException("WebFactory starts the host itself; use UseKestrel(Action<KestrelServerOptions>) and options.Listen.");

    protected override IHost CreateHost(IHostBuilder builder)
    {
        TaskCompletionSource startObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        builder.ConfigureContainer<ContainerBuilder>((_, container) =>
            container.RegisterDecorator<IHost>((_, _, host) => new DisposalGatedHost(host, startObserved.Task)));

        // ConfigureTestContainer is a Startup-class feature and is ignored by minimal hosting, so container overrides
        // go through the host builder, which runs them after the app's own ConfigureContainer callback.
        foreach (Action<ContainerBuilder> configure in _containerActions)
        {
            builder.ConfigureContainer<ContainerBuilder>((_, container) => configure(container));
        }

        // The base method starts the host in one blocking call, leaving nowhere to release the gate.
        // Its explicit port is not applied here, so use the options overload even on base-typed or
        // WithWebHostBuilder-derived factories, which bypass the guard above.
        try
        {
            IHost host = builder.Build();

            // StartAsync looks up the host's services before it returns its task; the task then carries whatever
            // exception the entry point ends with.
            Task start = host.StartAsync();
            startObserved.SetResult();
            start.GetAwaiter().GetResult();

            return host;
        }
        finally
        {
            // A failed build must not leave the entry point waiting to dispose its host.
            startObserved.TrySetResult();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach ((string key, string? value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        if (_appSettings.Count != 0)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(_appSettings));
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        foreach (Action<IServiceCollection> configure in _serviceActions)
        {
            builder.ConfigureServices(configure);
        }
    }

    /// <summary>
    /// Holds the host's disposal until the test's thread is observing the start. The entry point runs on its own thread
    /// and disposes the host when the start fails; if it got there first, the test would see the disposed container
    /// instead of the exception that ended the start.
    /// </summary>
    private sealed class DisposalGatedHost(IHost host, Task startObserved) : IHost, IAsyncDisposable
    {
        public IServiceProvider Services => host.Services;

        public Task StartAsync(CancellationToken cancellationToken) => host.StartAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken) => host.StopAsync(cancellationToken);

        public void Dispose()
        {
            startObserved.GetAwaiter().GetResult();
            host.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            await startObserved;
            await ((IAsyncDisposable)host).DisposeAsync();
        }
    }
}
