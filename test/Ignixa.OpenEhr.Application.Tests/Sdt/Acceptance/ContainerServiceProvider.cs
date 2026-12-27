// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Autofac;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// The <see cref="IServiceProvider"/> Medino's mediator resolves its handlers and behaviours from, over an Autofac
/// container: a service the container does not have is <see langword="null"/>, and an <see cref="IEnumerable{T}"/> of
/// one is empty, as Autofac answers both.
/// </summary>
internal sealed class ContainerServiceProvider(IComponentContext container) : IServiceProvider
{
    public object? GetService(Type serviceType) => container.ResolveOptional(serviceType);
}
