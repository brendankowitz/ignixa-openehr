// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Api.Errors;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Errors;

public sealed class OpenEhrErrorsTests
{
    [Fact]
    public async Task GivenStatusAndMessage_WhenWritten_ThenBodyIsOpenEhrErrorJson()
    {
        DefaultHttpContext context = CreateContext();

        await OpenEhrErrors.WriteAsync(context, StatusCodes.Status404NotFound, "Nothing here.", CancellationToken.None);

        context.Response.StatusCode.ShouldBe(404);
        context.Response.ContentType.ShouldBe("application/json; charset=utf-8");
        ReadBody(context).ShouldBe("""{"message":"Nothing here.","code":404,"errors":[]}""");
    }

    [Fact]
    public void GivenCodedErrorItem_WhenSerialized_ThenMatchesDvCodedTextShape()
    {
        var response = new OpenEhrErrorResponse(
            "Invalid.",
            400,
            [OpenEhrErrorItem.Local("Something is wrong", "ERR-1")]);

        string json = JsonSerializer.Serialize(response);

        json.ShouldBe(
            """{"message":"Invalid.","code":400,"errors":[{"_type":"DV_CODED_TEXT","value":"Something is wrong","defining_code":{"terminology_id":{"value":"local"},"code_string":"ERR-1"}}]}""");
    }

    [Theory]
    [InlineData(400, "The request is not valid.")]
    [InlineData(401, "Authentication is required to access this resource.")]
    [InlineData(403, "You are not authorized to access this resource.")]
    [InlineData(404, "The requested resource was not found.")]
    [InlineData(405, "The method is not allowed for this resource.")]
    [InlineData(406, "The requested media type is not supported.")]
    [InlineData(415, "The request content type is not supported.")]
    [InlineData(409, "Conflict")]
    [InlineData(503, "Service Unavailable")]
    public void GivenStatus_WhenGenericMessageRequested_ThenReturnsFixedText(int status, string expected)
    {
        OpenEhrErrors.GenericMessage(status).ShouldBe(expected);
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        return context;
    }

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);

        return reader.ReadToEnd();
    }
}
