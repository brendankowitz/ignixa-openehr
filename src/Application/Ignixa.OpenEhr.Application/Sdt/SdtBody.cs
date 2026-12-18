// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// A composition in a simplified format, as a request carries it: the template it is read against, its shape and its
/// UTF-8 JSON. The bytes are copied when the body is built, so the body owns them and they never change; they are kept
/// as sent, duplicate properties included, for the format to refuse. Compared by reference.
/// </summary>
public sealed class SdtBody
{
    /// <summary>Initializes a new instance of the <see cref="SdtBody"/> class with its own copy of <paramref name="utf8"/>.</summary>
    /// <param name="templateId">
    /// The template id the request names (the <c>openEHR-TEMPLATE_ID</c> header), compared ordinally as given.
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
        Utf8 = utf8.ToArray();
    }

    /// <summary>Gets the template id the body is read against.</summary>
    public string TemplateId { get; }

    /// <summary>Gets the format of <see cref="Utf8"/>.</summary>
    public SdtShape Shape { get; }

    /// <summary>Gets the body's UTF-8 JSON, owned by the body.</summary>
    public ReadOnlyMemory<byte> Utf8 { get; }
}
