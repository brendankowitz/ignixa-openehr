// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// An <see cref="IFhirSourceClient"/> serving answers by absolute URI (or, failing that, by URI prefix) and recording
/// every request. A URI it was not given fails the test. An answer is computed when the URI is requested, so a test can
/// act at that moment (throw, change the store as a concurrent writer would, or wait for another run at a barrier).
/// Answers are set up before the runs; requests may come from concurrent runs.
/// </summary>
internal sealed class FakeFhirSourceClient : IFhirSourceClient
{
    private readonly Dictionary<string, Func<CancellationToken, Task<FhirSourceRead>>> _answers = new(StringComparer.Ordinal);
    private readonly List<(string Prefix, Func<Uri, FhirSourceRead> Answer)> _prefixAnswers = [];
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
    public FakeFhirSourceClient ServeAwaiting(Uri uri, Func<Task<FhirSourceRead>> answer) => ServeAwaiting(uri, _ => answer());

    /// <summary>
    /// Serves an answer the request awaits, given the token the request was made with, so the answer can wait until the
    /// caller cancels it (a source that does not answer).
    /// </summary>
    public FakeFhirSourceClient ServeAwaiting(Uri uri, Func<CancellationToken, Task<FhirSourceRead>> answer)
    {
        _answers[uri.AbsoluteUri] = answer;
        return this;
    }

    public FakeFhirSourceClient Serve(string uri, string json) =>
        Serve(new Uri(uri, UriKind.Absolute), new FhirSourceRead.Succeeded(System.Text.Encoding.UTF8.GetBytes(json)));

    /// <summary>
    /// Answers every requested URI that starts with <paramref name="prefix"/> and has no answer of its own, computed from
    /// the URI (a source that serves whatever window it is asked for). An answer for the same prefix replaces the earlier
    /// one, as <see cref="Serve(Uri, FhirSourceRead)"/> does for a URI (a source whose history changed between runs).
    /// </summary>
    public FakeFhirSourceClient ServePrefix(string prefix, Func<Uri, FhirSourceRead> answer)
    {
        _prefixAnswers.RemoveAll(served => string.Equals(served.Prefix, prefix, StringComparison.Ordinal));
        _prefixAnswers.Add((prefix, answer));
        return this;
    }

    public Task<FhirSourceRead> GetAsync(TenantId tenantId, Uri requestUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_requested)
        {
            _requested.Add(requestUri.AbsoluteUri);
        }

        if (_answers.TryGetValue(requestUri.AbsoluteUri, out Func<CancellationToken, Task<FhirSourceRead>>? answer))
        {
            return answer(cancellationToken);
        }

        foreach ((string prefix, Func<Uri, FhirSourceRead> prefixAnswer) in _prefixAnswers)
        {
            if (requestUri.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Task.FromResult(prefixAnswer(requestUri));
            }
        }

        throw new InvalidOperationException($"The fake source was not given an answer for {requestUri.AbsoluteUri}.");
    }
}
