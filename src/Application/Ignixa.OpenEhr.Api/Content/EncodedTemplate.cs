// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>An OPT document encoded for a response: its bytes and the <c>charset</c> they are in.</summary>
/// <param name="Bytes">The document's bytes, with a byte order mark only where the encoding requires one.</param>
/// <param name="Charset">The charset that decodes <paramref name="Bytes"/>; it matches the document's XML declaration.</param>
public sealed record EncodedTemplate(ReadOnlyMemory<byte> Bytes, string Charset)
{
    /// <summary>Gets the response content type, <c>application/xml</c> with <see cref="Charset"/>.</summary>
    public string ContentType => $"application/xml; charset={Charset}";
}
