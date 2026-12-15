// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Endpoints;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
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

    [Fact]
    public async Task GivenTheHost_WhenSendingAnApiQueryAndAnApplicationQuery_ThenBothHandlersAreResolved()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using IServiceScope scope = factory.Services.CreateScope();
        IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        OpenEhrSystemInfo systemInfo = await mediator.SendAsync(new GetSystemInfoQuery(), CancellationToken.None);
        OpenEhrResult<IReadOnlyList<TemplateView>> templates = await mediator.SendAsync(new ListTemplatesQuery(new TenantId(1)), CancellationToken.None);

        systemInfo.ShouldBeSameAs(OpenEhrSystemInfo.For(aqlEnabled: false));
        templates.Value.ShouldBeEmpty();
    }
}
