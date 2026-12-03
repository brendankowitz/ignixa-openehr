// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Ignixa.OpenEhr.Api.Tests.ContentNegotiation;

public sealed class ContentNegotiationTests
{
    private const string TenantPath = "/tenant/1/openehr/v1";

    [Fact]
    public async Task GivenAcceptXml_WhenOptions_ThenNotAcceptable()
    {
        using HttpResponseMessage response = await SendWithAccept("application/xml");

        string message = await response.ShouldBeOpenEhrErrorAsync(406);
        message.ShouldBe("The requested media type is not supported; this resource produces application/json.");
    }

    [Theory]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("*/*")]
    [InlineData("application/*")]
    [InlineData("application/xml, application/json;q=0.5")]
    public async Task GivenAcceptableRange_WhenOptions_ThenOk(string accept)
    {
        using HttpResponseMessage response = await SendWithAccept(accept);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("application/json;q=0")]
    [InlineData("text/*")]
    [InlineData("application/jsonx")]
    [InlineData("application/json;q=0, */*")]
    public async Task GivenNoMatchingRange_WhenOptions_ThenNotAcceptable(string accept)
    {
        using HttpResponseMessage response = await SendWithAccept(accept);

        await response.ShouldBeOpenEhrErrorAsync(406);
    }

    [Fact]
    public async Task GivenNoAcceptHeader_WhenOptions_ThenOk()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync(TenantPath);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenTextPlainBody_WhenOptions_ThenUnsupportedMediaType()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Options, TenantPath);
        request.Content = new StringContent("hello", Encoding.UTF8, "text/plain");

        using HttpResponseMessage response = await client.SendAsync(request);

        string message = await response.ShouldBeOpenEhrErrorAsync(415);
        message.ShouldBe("The request content type is not supported; this resource consumes application/json.");
    }

    [Fact]
    public async Task GivenJsonBodyWithCharset_WhenOptions_ThenOk()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Options, TenantPath);
        request.Content = new StringContent("{}", Encoding.UTF8, new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" });

        using HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<HttpResponseMessage> SendWithAccept(string accept)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Options, TenantPath);
        request.Headers.TryAddWithoutValidation("Accept", accept);

        return await client.SendAsync(request);
    }
}
