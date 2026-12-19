// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

internal static class TestClient
{
    /// <summary>A client for the single-tenant base <see cref="Fixtures.BaseUri"/> over <paramref name="handler"/>.</summary>
    public static OpenEhrClient Create(FakeHttpMessageHandler handler, Func<CancellationToken, ValueTask<string?>>? accessTokenProvider = null)
        => new(new HttpClient(handler), OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")), accessTokenProvider);

    /// <summary>A client for <see cref="Fixtures.BaseUri"/> over <paramref name="handler"/> with <paramref name="options"/>.</summary>
    public static OpenEhrClient Create(FakeHttpMessageHandler handler, OpenEhrClientOptions options)
        => new(new HttpClient(handler), OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")), options: options);

    /// <summary>A client that sends and prefers canonical XML in <paramref name="ns"/>.</summary>
    public static OpenEhrClient CreateXml(FakeHttpMessageHandler handler, OpenEhrXmlNamespace ns = OpenEhrXmlNamespace.V2)
        => Create(handler, new OpenEhrClientOptions { Format = OpenEhrContentFormat.Xml, XmlNamespace = ns });
}
