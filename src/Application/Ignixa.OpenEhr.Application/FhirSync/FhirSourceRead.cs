// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The outcome of one <see cref="IFhirSourceClient.GetAsync"/>: the body the source answered with, or why there is
/// none. The hierarchy is closed: only the nested records derive from it. Nothing here quotes the source's response,
/// the request URL or a credential.
/// </summary>
public abstract record FhirSourceRead
{
    private FhirSourceRead()
    {
    }

    /// <summary>The source answered with a success status.</summary>
    /// <param name="Body">The response body as received, at most the tenant's <c>MaxResponseBytes</c>; not parsed.</param>
    public sealed record Succeeded(ReadOnlyMemory<byte> Body) : FhirSourceRead;

    /// <summary>The source answered 404 Not Found.</summary>
    public sealed record NotFound : FhirSourceRead;

    /// <summary>The source answered 410 Gone.</summary>
    public sealed record Gone : FhirSourceRead;

    /// <summary>The request failed or was refused before it was sent.</summary>
    /// <param name="Reason">A fixed sentence (see <see cref="HttpFhirSourceClient"/>'s constants).</param>
    public sealed record Failed(string Reason) : FhirSourceRead;

    /// <summary>
    /// The response exceeds <c>MaxResponseBytes</c>: its body was not read past the bound. A failure of the response
    /// rather than of the source, so a caller may ask for less (a history window with fewer versions) instead of failing.
    /// </summary>
    public sealed record TooLarge : FhirSourceRead;
}
