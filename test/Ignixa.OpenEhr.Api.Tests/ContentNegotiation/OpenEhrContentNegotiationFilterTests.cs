// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.ContentNegotiation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Ignixa.OpenEhr.Api.Tests.ContentNegotiation;

public sealed class OpenEhrContentNegotiationFilterTests
{
    [Theory]
    [InlineData(true, null, "text/plain", 415)]
    [InlineData(true, 0L, "text/plain", 415)]
    [InlineData(true, null, null, 415)]
    [InlineData(true, null, "application/json", 200)]
    [InlineData(false, 5L, "text/plain", 200)]
    [InlineData(false, null, null, 200)]
    public async Task GivenBodyDetectionFeature_WhenInvoked_ThenItDecidesWhetherTheRequestHasABody(
        bool canHaveBody,
        long? contentLength,
        string? contentType,
        int expectedStatus)
    {
        DefaultHttpContext context = CreateContext(contentLength, contentType);
        context.Features.Set<IHttpRequestBodyDetectionFeature>(new BodyDetectionFeature(canHaveBody));

        int status = await InvokeAsync(context);

        status.ShouldBe(expectedStatus);
    }

    [Theory]
    [InlineData(5L, "text/plain", 415)]
    [InlineData(5L, "application/json", 200)]
    [InlineData(0L, "text/plain", 200)]
    [InlineData(null, "text/plain", 200)]
    public async Task GivenNoBodyDetectionFeature_WhenInvoked_ThenContentLengthDecidesWhetherTheRequestHasABody(
        long? contentLength,
        string contentType,
        int expectedStatus)
    {
        DefaultHttpContext context = CreateContext(contentLength, contentType);

        int status = await InvokeAsync(context);

        status.ShouldBe(expectedStatus);
    }

    [Theory]
    [InlineData("application/json;q=0, */*", 406)]
    [InlineData("*/*, application/json;q=0", 406)]
    [InlineData("application/*;q=0, */*", 406)]
    [InlineData("*/*;q=0", 406)]
    [InlineData("application/json;q=0, application/*", 406)]
    [InlineData("application/json, */*;q=0", 200)]
    [InlineData("application/json;q=0.1, */*;q=0", 200)]
    [InlineData("application/*, application/json;q=0", 406)]
    [InlineData("text/*;q=0, application/*", 200)]
    [InlineData("application/xml, */*;q=0.1", 200)]
    public async Task GivenAcceptRanges_WhenInvoked_ThenTheMostSpecificMatchingRangeDecides(string accept, int expectedStatus)
    {
        DefaultHttpContext context = CreateContext(contentLength: null, contentType: null);
        context.Request.Headers.Accept = accept;

        int status = await InvokeAsync(context);

        status.ShouldBe(expectedStatus);
    }

    [Theory]
    [InlineData("application/xml")]
    [InlineData("*/*;q=0")]
    public async Task GivenAnEndpointWithoutRepresentation_WhenInvokedWithAnyAccept_ThenAcceptIsNotChecked(string accept)
    {
        DefaultHttpContext context = CreateContext(contentLength: null, contentType: null);
        context.Request.Headers.Accept = accept;
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(OpenEhrMediaTypesMetadata.WithoutRepresentation([])), "delete"));

        int status = await InvokeAsync(context);

        status.ShouldBe(200);
    }

    private static DefaultHttpContext CreateContext(long? contentLength, string? contentType)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Request.ContentLength = contentLength;
        context.Request.ContentType = contentType;

        return context;
    }

    private static async Task<int> InvokeAsync(DefaultHttpContext context)
    {
        var filter = new OpenEhrContentNegotiationFilter();
        var invocation = new DefaultEndpointFilterInvocationContext(context);

        await filter.InvokeAsync(invocation, _ => ValueTask.FromResult<object?>(Results.Ok()));

        return context.Response.StatusCode;
    }

    private sealed class BodyDetectionFeature(bool canHaveBody) : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody { get; } = canHaveBody;
    }
}
