// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>A request <see cref="LoopbackHttpServer"/> received.</summary>
/// <param name="Method">The request method.</param>
/// <param name="Target">The request target as sent: the path and query.</param>
/// <param name="Headers">The request headers (case-insensitive names).</param>
/// <param name="Body">The request body as UTF-8 text.</param>
public sealed record StubRequest(string Method, string Target, IReadOnlyDictionary<string, string> Headers, string Body)
{
    /// <summary>Gets the request's <c>Authorization</c> header, or null when it has none.</summary>
    public string? Authorization => Headers.TryGetValue("Authorization", out string? value) ? value : null;
}
