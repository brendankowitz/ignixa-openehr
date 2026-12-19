// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using System.Text.Unicode;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// A composition in a simplified format, as a request carries it: the template it is read against, its shape and its
/// UTF-8 JSON. The bytes are copied when the body is built and never handed out (<see cref="ToArray"/> returns another
/// copy), so the body owns them and nothing can change them, across every attempt of a command; they are kept as sent,
/// duplicate properties included, for the format to refuse. Compared by reference.
/// </summary>
public sealed class SdtBody
{
    private readonly byte[] _utf8;

    /// <summary>Initializes a new instance of the <see cref="SdtBody"/> class with its own copy of <paramref name="utf8"/>.</summary>
    /// <param name="templateId">
    /// The template id the request names (the <c>openehr-template-id</c> header, or its deprecated predecessor
    /// <c>openEHR-TEMPLATE_ID</c>), compared ordinally as given.
    /// </param>
    /// <param name="shape">The format of <paramref name="utf8"/>.</param>
    /// <param name="utf8">The body's UTF-8 JSON, bounded by the transport.</param>
    /// <exception cref="ArgumentNullException"><paramref name="templateId"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="shape"/> is not a defined shape.</exception>
    public SdtBody(string templateId, SdtShape shape, ReadOnlyMemory<byte> utf8)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        if (!Enum.IsDefined(shape))
        {
            throw new ArgumentOutOfRangeException(nameof(shape));
        }

        TemplateId = templateId;
        Shape = shape;
        _utf8 = utf8.ToArray();
    }

    /// <summary>Gets the template id the body is read against.</summary>
    public string TemplateId { get; }

    /// <summary>Gets the format of the body's JSON.</summary>
    public SdtShape Shape { get; }

    /// <summary>Gets the length of the body's UTF-8 JSON, in bytes.</summary>
    public int Length => _utf8.Length;

    /// <summary>Returns a copy of the body's UTF-8 JSON, the caller's to change.</summary>
    public byte[] ToArray() => (byte[])_utf8.Clone();

    /// <summary>Returns whether the body's bytes are valid UTF-8 throughout.</summary>
    internal bool IsValidUtf8() => Utf8.IsValid(_utf8);

    /// <summary>
    /// Parses the body's bytes with <paramref name="options"/> into a DOM that borrows them rather than copying them: the
    /// body never changes them, and they are reachable through the DOM alone.
    /// </summary>
    /// <exception cref="JsonException">The bytes are not one JSON value within <paramref name="options"/>.</exception>
    internal JsonDocument Parse(JsonDocumentOptions options) => JsonDocument.Parse(_utf8, options);
}
