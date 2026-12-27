// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Web.Composition;

namespace Ignixa.OpenEhr.Web.Tests;

public sealed class SqlAdmissionResponseTests
{
    [Fact]
    public async Task GivenClosedSqlAdmission_WhenAnOpenEhrRequestArrives_ThenItReceivesAnOpenEhrRetryable503()
    {
        await using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Authentication:Mode", "LocalDemo")
            .WithSetting("OpenEhr:Storage:Provider", "InMemory")
            .WithContainer(builder =>
            {
                // Register the real gate but don't start it as a hosted service: admission stays closed without SQL I/O.
                builder.Register(_ => new SqlTemplateAuthority(
                    "Server=unused;Database=unused",
                    BootstrapFhirConnectHandler.PendingOwnerPrefix,
                    BootstrapFhirConnectHandler.ProtectionOwner,
                    CancellationToken.None)).SingleInstance();
                builder.Register(context => new SqlServerOpenEhrStore(context.Resolve<SqlTemplateAuthority>(), () => { })).SingleInstance();
                builder.RegisterType<FhirConnectBootstrapService>().SingleInstance();
                builder.RegisterType<FhirSyncHostedService>().SingleInstance();
                builder.RegisterInstance<SqlSchemaProbe>(_ => throw new InvalidOperationException("The gate is not started, so it must not probe."));
                builder.RegisterType<OpenEhrServerModule.SqlAuthorityService>().SingleInstance();
            });
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/openehr/v1/ehr");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (response.Headers.RetryAfter?.Delta).ShouldBe(TimeSpan.FromSeconds(1));
        response.Headers.TryGetValues("Cache-Control", out IEnumerable<string>? cacheControl).ShouldBeTrue();
        cacheControl.ShouldBe(["no-store"]);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/json");
        await using Stream content = await response.Content.ReadAsStreamAsync();
        using JsonDocument body = await JsonDocument.ParseAsync(content);
        body.RootElement.GetProperty("message").GetString().ShouldBe("SQL storage is not ready.");
        body.RootElement.GetProperty("code").GetInt32().ShouldBe(503);
        body.RootElement.GetProperty("errors").GetArrayLength().ShouldBe(0);
    }
}
