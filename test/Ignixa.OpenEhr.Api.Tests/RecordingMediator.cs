// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Autofac;
using Medino;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>
/// An <see cref="IMediator"/> that records every request and forwards it to the real Medino mediator, so endpoints keep
/// their behaviour while a test inspects what they sent. Register it with <see cref="Register"/>, after the host's own
/// registrations, so it replaces the mediator <c>AddMedino</c> registered.
/// </summary>
internal sealed class RecordingMediator(IMediator inner, ConcurrentQueue<object> requests) : IMediator
{
    /// <summary>Replaces the container's <see cref="IMediator"/> with one that records into <paramref name="requests"/>.</summary>
    public static void Register(ContainerBuilder builder, ConcurrentQueue<object> requests) =>
        builder.Register(context => new RecordingMediator(new Mediator(context.Resolve<IServiceProvider>()), requests))
            .As<IMediator>()
            .InstancePerLifetimeScope();

    public Task SendAsync<TCommand>(TCommand command, CancellationToken cancellationToken)
        where TCommand : ICommand
    {
        requests.Enqueue(command);

        return inner.SendAsync(command, cancellationToken);
    }

    public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
    {
        requests.Enqueue(request);

        return inner.SendAsync(request, cancellationToken);
    }

    public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification =>
        inner.PublishAsync(notification, cancellationToken);
}
