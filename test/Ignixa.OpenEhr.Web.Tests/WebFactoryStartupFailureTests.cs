// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Autofac;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The entry point runs on its own thread, so it can fail and dispose the host before the test's thread has looked up
/// the services it waits for the start with. These tests force that order: the exception that ended the start must reach
/// the test, not the one of looking up services in the disposed host.
/// </summary>
public sealed class WebFactoryStartupFailureTests
{
    [Fact]
    public void GivenTheEntryPointDisposesTheHostFirst_WhenStartupThrows_ThenTheTestGetsThatException()
    {
        InvalidOperationException failure = new("The start failed.");
        using WebFactory factory = DisposingHostFirst((_, _) => throw failure);

        Exception surfaced = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        surfaced.ShouldBeSameAs(failure);
    }

    [Fact]
    public void GivenTheEntryPointDisposesTheHostFirst_WhenStartupIsCanceled_ThenTheTestGetsTheCancellation()
    {
        CancellationToken startToken = default;
        using WebFactory factory = DisposingHostFirst((lifetime, cancellationToken) =>
        {
            startToken = cancellationToken;
            lifetime.StopApplication();
            cancellationToken.ThrowIfCancellationRequested();
        });

        Exception surfaced = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        startToken.IsCancellationRequested.ShouldBeTrue();
        surfaced.ShouldBeAssignableTo<OperationCanceledException>()!.CancellationToken.ShouldBe(startToken);
    }

    // The type a lookup in a disposed host throws can also be what really ended the start.
    [Fact]
    public void GivenTheEntryPointDisposesTheHostFirst_WhenStartupThrowsObjectDisposed_ThenTheTestGetsThatException()
    {
        ObjectDisposedException failure = new("the startup service's own resource");
        using WebFactory factory = DisposingHostFirst((_, _) => throw failure);

        Exception surfaced = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        surfaced.ShouldBeSameAs(failure);
    }

    // Disposing the host after a failed start can fail too, and its exception is then the one the entry point ends with.
    [Fact]
    public void GivenTheEntryPointDisposesTheHostFirst_WhenThatDisposalThrows_ThenTheTestGetsTheDisposalException()
    {
        ObjectDisposedException failure = new("the startup service's own resource");
        using WebFactory factory = DisposingHostFirst(
            (_, _) => throw new InvalidOperationException("The start failed."),
            () => throw failure);

        Exception surfaced = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        surfaced.ShouldBeSameAs(failure);
    }

    private static WebFactory DisposingHostFirst(
        Action<IHostApplicationLifetime, CancellationToken> start,
        Action? dispose = null)
    {
        int testThread = Environment.CurrentManagedThreadId;

        return new WebFactory()
            .WithServices(services => services.AddSingleton<IHostedService>(provider =>
                new StartupService(
                    cancellationToken => start(provider.GetRequiredService<IHostApplicationLifetime>(), cancellationToken),
                    dispose)))
            .WithContainer(builder => builder.RegisterDecorator<IHost>((_, _, host) => new DisposedFirstHost(host, testThread)));
    }

    private sealed class StartupService(Action<CancellationToken> start, Action? dispose) : IHostedService, IDisposable
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            start(cancellationToken);

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose() => dispose?.Invoke();
    }

    /// <summary>
    /// Holds the test's thread at its first use of the host's services until the entry point's disposal of the host has
    /// run as far as it can on its own: to the end of the services, unless the factory makes it wait.
    /// </summary>
    private sealed class DisposedFirstHost(IHost host, int testThread) : IHost, IAsyncDisposable
    {
        // Only a start that never disposes the host runs into this; it fails the test instead of hanging it.
        private static readonly TimeSpan DisposalTimeout = TimeSpan.FromSeconds(60);

        private readonly TaskCompletionSource _disposalRan = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IServiceProvider Services
        {
            get
            {
                if (Environment.CurrentManagedThreadId == testThread)
                {
                    _disposalRan.Task.WaitAsync(DisposalTimeout).GetAwaiter().GetResult();
                }

                return host.Services;
            }
        }

        public Task StartAsync(CancellationToken cancellationToken) => host.StartAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken) => host.StopAsync(cancellationToken);

        public void Dispose() => host.Dispose();

        public async ValueTask DisposeAsync()
        {
            Task disposal = ((IAsyncDisposable)host).DisposeAsync().AsTask();
            _disposalRan.TrySetResult();
            await disposal;
        }
    }
}
