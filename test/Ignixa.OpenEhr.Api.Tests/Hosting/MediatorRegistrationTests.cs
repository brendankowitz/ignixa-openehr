// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Medino;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Hosting;

public sealed class MediatorRegistrationTests
{
    [Fact]
    public async Task GivenTheHost_WhenResolvingMediator_ThenResolves()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();

        IMediator mediator = factory.Services.GetRequiredService<IMediator>();

        mediator.ShouldNotBeNull();
    }
}
