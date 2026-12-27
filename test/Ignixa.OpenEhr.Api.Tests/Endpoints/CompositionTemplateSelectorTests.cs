// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class CompositionTemplateSelectorTests
{
    [Fact]
    public async Task GivenANonAsciiTemplateId_WhenPostedOverKestrelAsUtf8_ThenTheFlatCompositionIsCreated()
    {
        const string templateId = "evaluation-caf\u00E9";
        const string flat = "application/openehr.wt.flat+json";
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        factory.StartServer();
        string address = factory.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        using var handler = new SocketsHttpHandler
        {
            RequestHeaderEncodingSelector = (name, _) =>
                name.Equals("openehr-template-id", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : null,
        };
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri(address) };
        string xml = Templates.Text(Evaluation).Replace(Templates.MinimalEvaluationId, templateId, StringComparison.Ordinal);
        using HttpResponseMessage uploaded = await client.UploadAsync(SingleTenantBase, Encoding.UTF8.GetBytes(xml));
        uploaded.EnsureSuccessStatusCode();
        string ehrId = await client.CreateEhrAsync();
        string uid = await client.CreateCompositionAsync(
            ehrId, Compositions.Evaluation.Replace(Templates.MinimalEvaluationId, templateId, StringComparison.Ordinal));
        string path = $"{SingleTenantBase}/ehr/{ehrId}/composition";
        using HttpResponseMessage source = await client.SendJsonAsync(
            HttpMethod.Get, $"{path}/{uid}", null, Header("Accept", flat));
        source.EnsureSuccessStatusCode();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(await source.Content.ReadAsStringAsync(), Encoding.UTF8, flat),
        };
        request.Headers.Add("openehr-template-id", templateId);

        using HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("openehr-template-id", "A,B", false)]
    [InlineData("openehr-template-id", "A, B", false)]
    [InlineData("openehr-template-id", "stored,example", true)]
    [InlineData("openEHR-TEMPLATE_ID", "A,B", false)]
    [InlineData("openEHR-TEMPLATE_ID", "A, B", false)]
    [InlineData("openEHR-TEMPLATE_ID", "stored,example", true)]
    public async Task GivenACommaInTheTemplateHeader_WhenFlatCompositionIsPosted_Then400WithoutEcho(
        string header, string value, bool uploadTemplate)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        if (uploadTemplate)
        {
            string xml = Encoding.UTF8.GetString(Templates.Bytes("minimal_evaluation.opt"))
                .Replace(Templates.MinimalEvaluationId, value, StringComparison.Ordinal);
            using HttpResponseMessage uploaded = await client.UploadAsync(SingleTenantBase, Encoding.UTF8.GetBytes(xml));
            uploaded.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        string ehrId = await client.CreateEhrAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{SingleTenantBase}/ehr/{ehrId}/composition")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/openehr.wt.flat+json"),
        };
        request.Headers.Add(header, value);
        using HttpResponseMessage response = await client.SendAsync(request);

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldHaveSingleItem().ShouldBe("Supply exactly one valid openehr-template-id header value.");
        (await response.Content.ReadAsStringAsync()).ShouldNotContain(value);
    }
}
