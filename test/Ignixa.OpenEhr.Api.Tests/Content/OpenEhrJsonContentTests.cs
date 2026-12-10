// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Content;

public sealed class OpenEhrJsonContentTests
{
    private const string Hello = """{"_type":"DV_TEXT","value":"hello"}""";
    private const long HelloBytes = 35;

    private static readonly OpenEhrApiOptions DefaultOptions = new();

    [Fact]
    public void GivenTheHelloBody_WhenMeasured_ThenItIsAsLongAsTheLimitTestsAssume() =>
        ((long)Encoding.UTF8.GetByteCount(Hello)).ShouldBe(HelloBytes);

    [Fact]
    public async Task GivenCanonicalJsonOfTheExpectedType_WhenRead_ThenTheRmObjectIsReturned()
    {
        HttpRequest request = Request("""{"_type":"DV_TEXT","value":"hello"}""");

        OpenEhrResult<DvText> result = await OpenEhrJsonContent.ReadAsync<DvText>(request, DefaultOptions, CancellationToken.None);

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

        OpenEhrResult<DvText> result = await OpenEhrJsonContent.ReadAsync<DvText>(request, DefaultOptions, CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe([$"The request body is not canonical JSON for a DV_TEXT (at {path})."]);
    }

    [Fact]
    public async Task GivenAWrongValue_WhenRead_ThenTheMessageNeverQuotesTheValue()
    {
        HttpRequest request = Request("""{"_type":"DV_TEXT","value":["secret-value-123"]}""");

        OpenEhrResult<DvText> result = await OpenEhrJsonContent.ReadAsync<DvText>(request, DefaultOptions, CancellationToken.None);

        string.Join(" ", result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors).ShouldNotContain("secret-value-123");
    }

    // The serializer reports $.other_details['patient-secret']: a Hash key is data, so the path stops before it.
    [Fact]
    public async Task GivenAWrongValueUnderAHashKey_WhenRead_ThenThePathStopsAtTheHashAttributeAndNeverQuotesTheKey()
    {
        HttpRequest request = Request("""{"_type":"TRANSLATION_DETAILS","other_details":{"patient-secret":7}}""");

        OpenEhrResult<TranslationDetails> result = await OpenEhrJsonContent.ReadAsync<TranslationDetails>(request, DefaultOptions, CancellationToken.None);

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

        OpenEhrResult<Cluster> result = await OpenEhrJsonContent.ReadAsync<Cluster>(request, DefaultOptions, CancellationToken.None);

        string path = string.Concat(Enumerable.Repeat("/items[0]", 28));
        path.Length.ShouldBe(252);
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe([$"The request body is not canonical JSON for a CLUSTER (at {path})."]);
    }

    [Fact]
    public async Task GivenABodyOverAServerBodyLimitBelowTheJsonLimit_WhenRead_ThenAPayloadTooLargeRequestException()
    {
        HttpRequest request = Request(Hello, serverLimit: 10);

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadAsync<DvText>(request, DefaultOptions, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
    }

    // A host without the feature, or with its limit off, leaves the JSON limit; one that raised its limit (for template
    // uploads) does not raise it.
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, 100L * 1024 * 1024)]
    public async Task GivenNoLowerServerBodyLimit_WhenABodyOverTheJsonLimitIsRead_ThenAPayloadTooLargeRequestException(bool hasFeature, long? serverLimit)
    {
        HttpRequest required = hasFeature ? Request(Hello, serverLimit) : Request(Hello);
        HttpRequest optional = hasFeature ? Request(Hello, serverLimit) : Request(Hello);
        var options = new OpenEhrApiOptions { MaxJsonBodyBytes = HelloBytes - 1 };

        BadHttpRequestException requiredException = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadAsync<DvText>(required, options, CancellationToken.None));
        BadHttpRequestException optionalException = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadOptionalAsync<DvText>(optional, options, CancellationToken.None));

        requiredException.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
        optionalException.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
    }

    [Theory]
    [InlineData(HelloBytes, null)]
    [InlineData(OpenEhrApiOptions.DefaultMaxJsonBodyBytes, HelloBytes)]
    public async Task GivenABodyOfExactlyTheEffectiveLimit_WhenRead_ThenItIsRead(long jsonLimit, long? serverLimit)
    {
        HttpRequest request = Request(Hello, serverLimit);

        OpenEhrResult<DvText> result = await OpenEhrJsonContent.ReadAsync<DvText>(
            request, new OpenEhrApiOptions { MaxJsonBodyBytes = jsonLimit }, CancellationToken.None);

        result.Value.Value.ShouldBe("hello");
    }

    // The limit is applied before anything is buffered: a declared length over it is refused without reading a byte.
    [Fact]
    public async Task GivenADeclaredContentLengthOverTheJsonLimit_WhenRead_ThenAPayloadTooLargeRequestExceptionWithoutReadingTheBody()
    {
        var context = new DefaultHttpContext();
        context.Request.ContentLength = 11;
        context.Request.Body = new UnreadableStream();

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadAsync<DvText>(context.Request, new OpenEhrApiOptions { MaxJsonBodyBytes = 10 }, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAnUndeclaredBodyOverTheJsonLimit_WhenRead_ThenPayloadTooLargeWithoutReadingTheWholeBody(bool hasRaisedServerLimit)
    {
        var stream = new CountingStream(totalLength: 10_000_000);
        HttpRequest request = Request(stream);
        if (hasRaisedServerLimit)
        {
            request.HttpContext.Features.Set<IHttpMaxRequestBodySizeFeature>(new BodySizeFeature(100L * 1024 * 1024));
        }

        var options = new OpenEhrApiOptions { MaxJsonBodyBytes = 1000 };

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadAsync<DvText>(request, options, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
        stream.BytesRead.ShouldBeLessThanOrEqualTo(options.MaxJsonBodyBytes + 1);
    }

    [Fact]
    public async Task GivenAnEmptyBody_WhenReadAsOptional_ThenNoResult()
    {
        HttpRequest request = Request(string.Empty);

        OpenEhrResult<DvText>? result = await OpenEhrJsonContent.ReadOptionalAsync<DvText>(request, DefaultOptions, CancellationToken.None);

        result.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"_type":"DV_TEXT","value":"hello"}""", null)]
    [InlineData(" ", "The request body is not canonical JSON for a DV_TEXT (at /).")]
    [InlineData("""{"_type":"DV_BOOLEAN","value":true}""", "The request body is not canonical JSON for a DV_TEXT (at /_type).")]
    public async Task GivenANonEmptyBody_WhenReadAsOptional_ThenItIsReadAsARequiredBodyIs(string body, string? error)
    {
        HttpRequest request = Request(body);

        OpenEhrResult<DvText>? result = await OpenEhrJsonContent.ReadOptionalAsync<DvText>(request, DefaultOptions, CancellationToken.None);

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
    public async Task GivenAnOptionalBodyOverAServerBodyLimitBelowTheJsonLimit_WhenRead_ThenAPayloadTooLargeRequestException()
    {
        HttpRequest request = Request(Hello, serverLimit: 10);

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => OpenEhrJsonContent.ReadOptionalAsync<DvText>(request, DefaultOptions, CancellationToken.None));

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

    // A body with no server limit feature.
    private static HttpRequest Request(string body) =>
        Request(new MemoryStream(Encoding.UTF8.GetBytes(body)));

    private static HttpRequest Request(Stream body)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = body;

        return context.Request;
    }

    // A body whose server reports serverLimit (null: its limit is off).
    private static HttpRequest Request(string body, long? serverLimit)
    {
        HttpRequest request = Request(body);
        request.HttpContext.Features.Set<IHttpMaxRequestBodySizeFeature>(new BodySizeFeature(serverLimit));

        return request;
    }

    private sealed class BodySizeFeature(long? maxRequestBodySize) : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => true;

        public long? MaxRequestBodySize { get; set; } = maxRequestBodySize;
    }

    private sealed class UnreadableStream : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("The body was read.");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The body was read.");

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The body was read.");
    }

    private sealed class CountingStream(long totalLength) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int count = (int)Math.Min(buffer.Length, totalLength - BytesRead);
            buffer[..count].Clear();
            BytesRead += count;

            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return ValueTask.FromResult(Read(buffer.Span));
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
