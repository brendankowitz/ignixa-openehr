// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Content;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Ignixa.OpenEhr.Api.Tests.Content;

/// <summary>
/// The FHIR Connect body cap is enforced at the transport: the server's own limit for the request is lowered to the cap
/// before anything is read (so Kestrel stops an oversized chunked body itself), a declared length over it is refused
/// unread, and at most the cap plus one byte is read otherwise.
/// </summary>
public sealed class FhirConnectRequestBodyTests
{
    [Fact]
    public async Task GivenAWritableServerLimitAboveTheCap_WhenRead_ThenTheServerLimitIsLoweredToTheCapAndTheBodyReturned()
    {
        var feature = new LimitFeature(30_000_000, isReadOnly: false);
        HttpRequest request = Request(new MemoryStream([1, 2, 3]), feature);

        byte[] read = await FhirConnectRequestBody.ReadAsync(request, limit: 1000, CancellationToken.None);

        read.ShouldBe([1, 2, 3]);
        feature.MaxRequestBodySize.ShouldBe(1000);
    }

    [Fact]
    public async Task GivenAWritableServerLimitBelowTheCap_WhenRead_ThenTheServerLimitIsKept()
    {
        var feature = new LimitFeature(500, isReadOnly: false);
        HttpRequest request = Request(new CountingStream(totalLength: 10), feature);

        await FhirConnectRequestBody.ReadAsync(request, limit: 1000, CancellationToken.None);

        feature.MaxRequestBodySize.ShouldBe(500);
    }

    [Fact]
    public async Task GivenAServerLimitThatIsOff_WhenRead_ThenTheServerLimitBecomesTheCap()
    {
        var feature = new LimitFeature(null, isReadOnly: false);
        HttpRequest request = Request(new CountingStream(totalLength: 10), feature);

        await FhirConnectRequestBody.ReadAsync(request, limit: 1000, CancellationToken.None);

        feature.MaxRequestBodySize.ShouldBe(1000);
    }

    // A read-only feature (the body is already being read, or a host that fixes it) is left alone; the read still stops.
    [Fact]
    public async Task GivenAReadOnlyServerLimit_WhenABodyOverTheCapIsRead_Then413AfterAtMostOneByteBeyondTheCap()
    {
        var feature = new LimitFeature(30_000_000, isReadOnly: true);
        var stream = new CountingStream(totalLength: 10_000_000);
        HttpRequest request = Request(stream, feature);

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => FhirConnectRequestBody.ReadAsync(request, limit: 1000, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
        stream.BytesRead.ShouldBe(1001);
        feature.MaxRequestBodySize.ShouldBe(30_000_000);
    }

    [Fact]
    public async Task GivenAServerLimitBelowTheCap_WhenABodyOverTheServerLimitIsRead_Then413()
    {
        var stream = new CountingStream(totalLength: 10_000);
        HttpRequest request = Request(stream, new LimitFeature(500, isReadOnly: true));

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => FhirConnectRequestBody.ReadAsync(request, limit: 1000, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
        stream.BytesRead.ShouldBe(501);
    }

    [Fact]
    public async Task GivenADeclaredContentLengthOverTheCap_WhenRead_Then413WithoutReadingTheBody()
    {
        var stream = new CountingStream(totalLength: 2000);
        HttpRequest request = Request(stream, feature: null);
        request.ContentLength = 2000;

        BadHttpRequestException exception = await Should.ThrowAsync<BadHttpRequestException>(
            () => FhirConnectRequestBody.ReadAsync(request, limit: 1000, CancellationToken.None));

        exception.StatusCode.ShouldBe(StatusCodes.Status413PayloadTooLarge);
        stream.BytesRead.ShouldBe(0);
    }

    [Fact]
    public async Task GivenNoServerLimitFeatureAndABodyOfExactlyTheCap_WhenRead_ThenItIsReturned()
    {
        HttpRequest request = Request(new CountingStream(totalLength: 1000), feature: null);

        byte[] read = await FhirConnectRequestBody.ReadAsync(request, limit: 1000, CancellationToken.None);

        read.Length.ShouldBe(1000);
    }

    [Fact]
    public async Task GivenACanceledToken_WhenRead_ThenThrows()
    {
        HttpRequest request = Request(new CountingStream(totalLength: 10), feature: null);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => FhirConnectRequestBody.ReadAsync(request, limit: 100, cts.Token));
    }

    private static HttpRequest Request(Stream body, IHttpMaxRequestBodySizeFeature? feature)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = body;
        context.Features.Set(feature);

        return context.Request;
    }

    private sealed class LimitFeature(long? limit, bool isReadOnly) : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => isReadOnly;

        public long? MaxRequestBodySize
        {
            get => limit;
            set
            {
                if (isReadOnly)
                {
                    throw new InvalidOperationException("The limit is read-only.");
                }

                limit = value;
            }
        }
    }
}
