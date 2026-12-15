// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// An <see cref="IFhirSourceClient"/> serving answers by absolute URI and recording every request. A URI it was not
/// given fails the test. An answer is computed when the URI is requested, so a test can act at that moment (throw, or
/// change the store as a concurrent writer would).
/// </summary>
internal sealed class FakeFhirSourceClient : IFhirSourceClient
{
    private readonly Dictionary<string, Func<FhirSourceRead>> _answers = new(StringComparer.Ordinal);

    public List<string> Requested { get; } = [];

    public FakeFhirSourceClient Serve(Uri uri, FhirSourceRead read) => Serve(uri, () => read);

    public FakeFhirSourceClient Serve(Uri uri, Func<FhirSourceRead> answer)
    {
        _answers[uri.AbsoluteUri] = answer;
        return this;
    }

    public FakeFhirSourceClient Serve(string uri, string json) =>
        Serve(new Uri(uri, UriKind.Absolute), new FhirSourceRead.Succeeded(System.Text.Encoding.UTF8.GetBytes(json)));

    public Task<FhirSourceRead> GetAsync(TenantId tenantId, Uri requestUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requested.Add(requestUri.AbsoluteUri);
        return _answers.TryGetValue(requestUri.AbsoluteUri, out Func<FhirSourceRead>? answer)
            ? Task.FromResult(answer())
            : throw new InvalidOperationException($"The fake source was not given an answer for {requestUri.AbsoluteUri}.");
    }
}
