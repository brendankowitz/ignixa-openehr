// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.ContentNegotiation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ignixa.OpenEhr.Api.Tests.ContentNegotiation;

public sealed class OpenEhrMediaTypesMetadataTests
{
    [Theory]
    [InlineData("*/*")]
    [InlineData("application/*")]
    [InlineData("*/json")]
    [InlineData("application")]
    [InlineData("application/")]
    [InlineData("/json")]
    [InlineData("application/json/extra")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenAProducedMediaTypeThatIsNotAConcreteTypeAndSubtype_WhenCreated_ThenThrowsArgumentException(string mediaType)
    {
        Should.Throw<ArgumentException>(() => new OpenEhrMediaTypesMetadata(["application/json"], [mediaType]));
    }

    [Theory]
    [InlineData("*/*")]
    [InlineData("text/*")]
    [InlineData("json")]
    public void GivenAConsumedMediaTypeThatIsNotAConcreteTypeAndSubtype_WhenCreated_ThenThrowsArgumentException(string mediaType)
    {
        Should.Throw<ArgumentException>(() => new OpenEhrMediaTypesMetadata([mediaType], ["application/json"]));
    }

    [Fact]
    public void GivenNoProducedMediaType_WhenCreated_ThenThrowsArgumentException()
    {
        Should.Throw<ArgumentException>(() => new OpenEhrMediaTypesMetadata(["application/json"], []));
    }

    [Fact]
    public void GivenNoConsumedMediaType_WhenCreated_ThenItIsAllowedForEndpointsWithoutABody()
    {
        var metadata = new OpenEhrMediaTypesMetadata([], ["application/json"]);

        metadata.Consumes.ShouldBeEmpty();
    }

    [Fact]
    public void GivenNoRepresentation_WhenCreated_ThenItProducesNothingAndKeepsWhatItConsumes()
    {
        OpenEhrMediaTypesMetadata metadata = OpenEhrMediaTypesMetadata.WithoutRepresentation(["application/json"]);

        metadata.Consumes.ShouldBe(["application/json"]);
        metadata.Produces.ShouldBeEmpty();
    }

    [Fact]
    public void GivenConcreteMediaTypes_WhenCreated_ThenTheyAreKept()
    {
        var metadata = new OpenEhrMediaTypesMetadata(["application/json", "application/xml"], ["application/json"]);

        metadata.Consumes.ShouldBe(["application/json", "application/xml"]);
        metadata.Produces.ShouldBe(["application/json"]);
    }

    [Fact]
    public async Task GivenAWildcardMediaType_WhenMappingTheEndpoint_ThenThrowsAtMappingTime()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        await using WebApplication app = builder.Build();

        Should.Throw<ArgumentException>(() =>
            app.MapGet("/", () => Results.Ok()).WithOpenEhrMediaTypes(["application/json"], ["*/*"]));
    }
}
