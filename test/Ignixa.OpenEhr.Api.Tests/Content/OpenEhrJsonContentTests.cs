// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Content;

public sealed class OpenEhrJsonContentTests
{
    [Fact]
    public async Task GivenCanonicalJsonOfTheExpectedType_WhenRead_ThenTheRmObjectIsReturned()
    {
        HttpRequest request = Request("""{"_type":"DV_TEXT","value":"hello"}""");

        OpenEhrResult<DvText> result = await OpenEhrJsonContent.ReadAsync<DvText>(request, CancellationToken.None);

        result.Value.Value.ShouldBe("hello");
    }

    [Theory]
    [InlineData("", "/")]
    [InlineData("{", "/")]
    [InlineData("""{"_type":"DV_BOOLEAN","value":true}""", "/_type")]
    [InlineData("""{"_type":"DV_TEXT","value":"x"} trailing""", "/")]
    [InlineData("""{"_type":"DV_TEXT","value":12345}""", "/value")]
    [InlineData("""{"_type":"DV_TEXT","value":"x","mappings":[{"_type":"TERM_MAPPING","match":"=","target":{"code_string":7}}]}""", "/mappings[0]/target/code_string")]
    public async Task GivenABodyThatIsNotCanonicalJsonOfTheType_WhenRead_ThenInvalidWithAFixedMessageAndTheSafePath(string body, string path)
    {
        HttpRequest request = Request(body);

        OpenEhrResult<DvText> result = await OpenEhrJsonContent.ReadAsync<DvText>(request, CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe([$"The request body is not canonical JSON for a DV_TEXT (at {path})."]);
    }

    [Fact]
    public async Task GivenAWrongValue_WhenRead_ThenTheMessageNeverQuotesTheValue()
    {
        HttpRequest request = Request("""{"_type":"DV_TEXT","value":["secret-value-123"]}""");

        OpenEhrResult<DvText> result = await OpenEhrJsonContent.ReadAsync<DvText>(request, CancellationToken.None);

        string.Join(" ", result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors).ShouldNotContain("secret-value-123");
    }

    // The serializer reports $.other_details['patient-secret']: a Hash key is data, so the path stops before it.
    [Fact]
    public async Task GivenAWrongValueUnderAHashKey_WhenRead_ThenThePathStopsAtTheHashAttributeAndNeverQuotesTheKey()
    {
        HttpRequest request = Request("""{"_type":"TRANSLATION_DETAILS","other_details":{"patient-secret":7}}""");

        OpenEhrResult<TranslationDetails> result = await OpenEhrJsonContent.ReadAsync<TranslationDetails>(request, CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The request body is not canonical JSON for a TRANSLATION_DETAILS (at /other_details)."]);
    }

    // 30 nested clusters put the error at /items[0] x 30 /name/value, 281 characters; the reported path is cut at the
    // last segment boundary within 256 characters.
    [Fact]
    public async Task GivenAnErrorPathLongerThanTheReportedLimit_WhenRead_ThenThePathIsCutAtASegmentBoundaryWithinTheLimit()
    {
        string body = """{"_type":"CLUSTER","archetype_node_id":"at1","name":{"_type":"DV_TEXT","value":12}}""";
        for (int level = 0; level < 30; level++)
        {
            body = $$"""{"_type":"CLUSTER","archetype_node_id":"at1","items":[{{body}}]}""";
        }

        HttpRequest request = Request(body);

        OpenEhrResult<Cluster> result = await OpenEhrJsonContent.ReadAsync<Cluster>(request, CancellationToken.None);

        string path = string.Concat(Enumerable.Repeat("/items[0]", 28));
        path.Length.ShouldBe(252);
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe([$"The request body is not canonical JSON for a CLUSTER (at {path})."]);
    }

    [Fact]
    public async Task GivenABodyLargerThanTheServerBodyLimit_WhenRead_ThenAPayloadTooLargeRequestException()
    {
        HttpRequest request = Request("""{"_type":"DV_TEXT","value":"hello"}""", maxRequestBodySize: 10);

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadAsync<DvText>(request, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
    }

    [Fact]
    public async Task GivenAnEmptyBody_WhenReadAsOptional_ThenNoResult()
    {
        HttpRequest request = Request(string.Empty);

        OpenEhrResult<DvText>? result = await OpenEhrJsonContent.ReadOptionalAsync<DvText>(request, CancellationToken.None);

        result.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"_type":"DV_TEXT","value":"hello"}""", null)]
    [InlineData(" ", "The request body is not canonical JSON for a DV_TEXT (at /).")]
    [InlineData("""{"_type":"DV_BOOLEAN","value":true}""", "The request body is not canonical JSON for a DV_TEXT (at /_type).")]
    public async Task GivenANonEmptyBody_WhenReadAsOptional_ThenItIsReadAsARequiredBodyIs(string body, string? error)
    {
        HttpRequest request = Request(body);

        OpenEhrResult<DvText>? result = await OpenEhrJsonContent.ReadOptionalAsync<DvText>(request, CancellationToken.None);

        if (error is null)
        {
            result.ShouldNotBeNull().Value.Value.ShouldBe("hello");
        }
        else
        {
            result.ShouldNotBeNull().Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([error]);
        }
    }

    [Fact]
    public async Task GivenAnOptionalBodyLargerThanTheServerBodyLimit_WhenRead_ThenAPayloadTooLargeRequestException()
    {
        HttpRequest request = Request("""{"_type":"DV_TEXT","value":"hello"}""", maxRequestBodySize: 10);

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadOptionalAsync<DvText>(request, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
    }

    [Fact]
    public async Task GivenAnRmObject_WhenTheResultIsExecuted_ThenItIsWrittenAsCanonicalUtf8Json()
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();

        await OpenEhrJsonContent.Result(new DvText { Value = "caf\u00e9 +05:30" }).ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(200);
        context.Response.ContentType.ShouldBe("application/json; charset=utf-8");
        Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()).ShouldBe("""{"_type":"DV_TEXT","value":"café +05:30"}""");
    }

    private static HttpRequest Request(string body, long? maxRequestBodySize = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        if (maxRequestBodySize is not null)
        {
            context.Features.Set<IHttpMaxRequestBodySizeFeature>(new BodySizeFeature(maxRequestBodySize));
        }

        return context.Request;
    }

    private sealed class BodySizeFeature(long? maxRequestBodySize) : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => true;

        public long? MaxRequestBodySize { get; set; } = maxRequestBodySize;
    }
}
