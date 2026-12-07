// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

internal static class TestClient
{
    /// <summary>A client for the single-tenant base <see cref="Fixtures.BaseUri"/> over <paramref name="handler"/>.</summary>
    public static OpenEhrClient Create(FakeHttpMessageHandler handler, Func<CancellationToken, ValueTask<string?>>? accessTokenProvider = null)
        => new(new HttpClient(handler), OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")), accessTokenProvider);
}
