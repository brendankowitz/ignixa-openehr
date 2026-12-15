// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// An <see cref="IFhirSourceClient"/> serving answers by absolute URI and recording every request. A URI it was not
/// given fails the test. An answer is computed when the URI is requested, so a test can act at that moment (throw,
/// change the store as a concurrent writer would, or wait for another run at a barrier). Answers are set up before the
/// runs; requests may come from concurrent runs.
/// </summary>
internal sealed class FakeFhirSourceClient : IFhirSourceClient
{
    private readonly Dictionary<string, Func<Task<FhirSourceRead>>> _answers = new(StringComparer.Ordinal);
    private readonly List<string> _requested = [];

    /// <summary>Gets a snapshot of the requested URIs, in request order.</summary>
    public IReadOnlyList<string> Requested
    {
        get
        {
            lock (_requested)
            {
                return [.. _requested];
            }
        }
    }

    public void ClearRequested()
    {
        lock (_requested)
        {
            _requested.Clear();
        }
    }

    public FakeFhirSourceClient Serve(Uri uri, FhirSourceRead read) => Serve(uri, () => read);

    public FakeFhirSourceClient Serve(Uri uri, Func<FhirSourceRead> answer) => ServeAwaiting(uri, () => Task.FromResult(answer()));

    /// <summary>Serves an answer the request awaits, so a run can be held (at a barrier) while it is requested.</summary>
    public FakeFhirSourceClient ServeAwaiting(Uri uri, Func<Task<FhirSourceRead>> answer)
    {
        _answers[uri.AbsoluteUri] = answer;
        return this;
    }

    public FakeFhirSourceClient Serve(string uri, string json) =>
        Serve(new Uri(uri, UriKind.Absolute), new FhirSourceRead.Succeeded(System.Text.Encoding.UTF8.GetBytes(json)));

    public Task<FhirSourceRead> GetAsync(TenantId tenantId, Uri requestUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_requested)
        {
            _requested.Add(requestUri.AbsoluteUri);
        }

        return _answers.TryGetValue(requestUri.AbsoluteUri, out Func<Task<FhirSourceRead>>? answer)
            ? answer()
            : throw new InvalidOperationException($"The fake source was not given an answer for {requestUri.AbsoluteUri}.");
    }
}
