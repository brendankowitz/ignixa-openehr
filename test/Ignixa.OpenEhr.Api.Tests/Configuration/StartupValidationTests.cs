// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Autofac;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Tests.Configuration;

public sealed class StartupValidationTests
{
    [Fact]
    public void GivenTenantZeroConfigured_WhenHostStarts_ThenFailsNamingTheReservedTenant()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Tenancy:Tenants:0:TenantId", "0");

        string message = StartupFailure(factory);

        message.ShouldContain("Tenant 0 is reserved");
    }

    [Fact]
    public void GivenDuplicateTenantIds_WhenHostStarts_ThenFails()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
            .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "1");

        string message = StartupFailure(factory);

        message.ShouldContain("Tenant id 1 is configured more than once");
    }

    [Fact]
    public void GivenSingleTenantModeWithTwoTenants_WhenHostStarts_ThenFails()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");

        string message = StartupFailure(factory);

        message.ShouldContain("SingleTenant mode requires exactly one tenant");
    }

    [Fact]
    public void GivenLocalDemoInProduction_WhenHostStarts_ThenFailsNamingTheDevelopmentRestriction()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithEnvironment("Production");

        string message = StartupFailure(factory);

        message.ShouldContain("LocalDemo is allowed only in the Development environment");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("209715201")]
    public void GivenATemplateUploadLimitOutOfRange_WhenHostStarts_ThenFailsNamingTheSettingAndItsRange(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxTemplateUploadBytes", value);

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:MaxTemplateUploadBytes must be between 1 and 209715200 bytes");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10001")]
    public void GivenAContributionVersionsLimitOutOfRange_WhenHostStarts_ThenFailsNamingTheSettingAndItsRange(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxContributionVersions", value);

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:MaxContributionVersions must be between 1 and 10000");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("10000")]
    public async Task GivenAContributionVersionsLimitAtItsRangeEnds_WhenHostStarts_ThenStarts(string value)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxContributionVersions", value);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("104857601")]
    public void GivenAJsonBodyLimitOutOfRange_WhenHostStarts_ThenFailsNamingTheSettingAndItsRange(string value)
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxJsonBodyBytes", value);

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:MaxJsonBodyBytes must be between 1 and 104857600 bytes");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("104857600")]
    public async Task GivenAJsonBodyLimitAtItsRangeEnds_WhenHostStarts_ThenStarts(string value)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:MaxJsonBodyBytes", value);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void GivenBothApiLimitsOutOfRange_WhenHostStarts_ThenTheFailureNamesBoth()
    {
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:MaxTemplateUploadBytes", "0")
            .WithSetting("OpenEhr:Api:MaxContributionVersions", "0");

        string message = StartupFailure(factory);

        message.ShouldContain("OpenEhr:Api:MaxTemplateUploadBytes must be between 1 and 209715200 bytes");
        message.ShouldContain("OpenEhr:Api:MaxContributionVersions must be between 1 and 10000");
    }

    [Fact]
    public async Task GivenLocalDemoInDevelopment_WhenHostStarts_ThenStarts()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithEnvironment("Development");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // The test host starts the host the entry point built while the entry point goes on running. A failure the entry
    // point raised only in RunAsync disposed the host first, so the test host failed resolving from it instead.
    [Fact]
    public void GivenAnInvalidSettingValidatedOnStart_WhenTheEntryPointRunsAheadOfTheTestHost_ThenTheFailureIsTheValidationError()
    {
        using var hostDisposed = new ManualResetEventSlim();
        using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:MaxTemplateUploadBytes", "0")
            .WithContainer(container => container.RegisterBuildCallback(scope => scope.CurrentScopeEnding += (_, _) => hostDisposed.Set()))
            .WithBeforeHostStart(() => hostDisposed.Wait(TimeSpan.FromSeconds(2)));

        Exception exception = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        List<Exception> chain = Chain(exception);
        chain.ShouldNotContain(e => e is ObjectDisposedException);
        chain.OfType<OptionsValidationException>().ShouldHaveSingleItem()
            .Message.ShouldContain("OpenEhr:Api:MaxTemplateUploadBytes must be between 1 and 209715200 bytes");
    }

    private static string StartupFailure(OpenEhrFactory factory)
    {
        Exception exception = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        return string.Join(Environment.NewLine, Chain(exception).Select(e => e.Message));
    }

    private static List<Exception> Chain(Exception exception)
    {
        List<Exception> chain = [];
        Queue<Exception> pending = new([exception]);
        while (pending.TryDequeue(out Exception? current))
        {
            chain.Add(current);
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

        return chain;
    }
}
