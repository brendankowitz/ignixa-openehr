// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Autofac;
using Medino;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>
/// An <see cref="IMediator"/> that answers every request with one canned response and records the requests, so a test
/// states what the Application returned and observes how the endpoint answers it. Register it with
/// <see cref="Register"/>, after the host's own registrations.
/// </summary>
internal sealed class CannedMediator(object response, ConcurrentQueue<object> requests) : IMediator
{
    public static void Register(ContainerBuilder builder, object response, ConcurrentQueue<object> requests) =>
        builder.Register(_ => new CannedMediator(response, requests)).As<IMediator>().InstancePerLifetimeScope();

    public Task SendAsync<TCommand>(TCommand command, CancellationToken cancellationToken)
        where TCommand : ICommand =>
        throw new InvalidOperationException("The canned mediator answers requests with a response only.");

    public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
    {
        requests.Enqueue(request);

        return Task.FromResult((TResponse)response);
    }

    public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification =>
        Task.CompletedTask;
}
