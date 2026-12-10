// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;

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

    [Fact]
    public async Task GivenLocalDemoInDevelopment_WhenHostStarts_ThenStarts()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithEnvironment("Development");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static string StartupFailure(OpenEhrFactory factory)
    {
        Exception exception = Should.Throw<Exception>(() => factory.CreateClient().Dispose());

        return Flatten(exception);
    }

    private static string Flatten(Exception exception)
    {
        List<string> messages = [];
        Queue<Exception> pending = new([exception]);
        while (pending.TryDequeue(out Exception? current))
        {
            messages.Add(current.Message);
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

        return string.Join(Environment.NewLine, messages);
    }
}
