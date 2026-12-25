// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class CompositionTemplateSelectorTests
{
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
