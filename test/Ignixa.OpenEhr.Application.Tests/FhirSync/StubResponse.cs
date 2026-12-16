// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>A response <see cref="LoopbackHttpServer"/> writes.</summary>
/// <param name="Status">The status code.</param>
/// <param name="Body">The body bytes written.</param>
public sealed record StubResponse(int Status, ReadOnlyMemory<byte> Body)
{
    /// <summary>Gets the extra headers.</summary>
    public IReadOnlyList<(string Name, string Value)> Headers { get; init; } = [];

    /// <summary>Gets whether no <c>Content-Length</c> is sent, so the body ends when the connection closes.</summary>
    public bool OmitContentLength { get; init; }

    /// <summary>Gets a <c>Content-Length</c> to declare instead of the body's length.</summary>
    public long? DeclaredLength { get; init; }

    public static StubResponse Json(int status, string json) =>
        new(status, Encoding.UTF8.GetBytes(json)) { Headers = [("Content-Type", "application/fhir+json")] };

    public static StubResponse Empty(int status) => new(status, ReadOnlyMemory<byte>.Empty);
}
