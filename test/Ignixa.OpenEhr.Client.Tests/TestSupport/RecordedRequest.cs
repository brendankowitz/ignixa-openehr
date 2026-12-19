// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

/// <summary>
/// What the client put on the wire, captured inside the handler before the response is produced. Header
/// values are the raw (non-validated) strings, so a malformed value shows up exactly as it was sent.
/// </summary>
internal sealed record RecordedRequest(
    string Method,
    string Uri,
    IReadOnlyDictionary<string, string> Headers,
    string? Body,
    byte[]? BodyBytes = null)
{
    /// <summary>The value of a request or content header, or <c>null</c> when it was not sent.</summary>
    public string? Header(string name) => Headers.TryGetValue(name, out string? value) ? value : null;
}
