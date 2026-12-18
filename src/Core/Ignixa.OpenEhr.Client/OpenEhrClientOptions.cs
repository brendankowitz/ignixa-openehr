// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// How an <see cref="OpenEhrClient"/> exchanges RM objects with the server. Immutable once created; one instance may be
/// shared by any number of clients.
/// </summary>
/// <remarks>
/// The format governs RM request bodies and the <c>Accept</c> of RM reads and of writes that ask for a representation.
/// Responses are decoded by the media type the server labels them with, whatever the format.
/// </remarks>
public sealed class OpenEhrClientOptions
{
    private readonly OpenEhrContentFormat _format = OpenEhrContentFormat.Json;
    private readonly OpenEhrXmlNamespace _xmlNamespace = OpenEhrXmlNamespace.V2;

    /// <summary>The representation RM objects are sent in and asked for. Defaults to <see cref="OpenEhrContentFormat.Json"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined format.</exception>
    public OpenEhrContentFormat Format
    {
        get => _format;
        init => _format = value is OpenEhrContentFormat.Json or OpenEhrContentFormat.Xml
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The content format is not defined.");
    }

    /// <summary>
    /// The namespace RM request bodies are written in when <see cref="Format"/> is <see cref="OpenEhrContentFormat.Xml"/>.
    /// Defaults to <see cref="OpenEhrXmlNamespace.V2"/>. Responses in either namespace are read.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined namespace profile.</exception>
    public OpenEhrXmlNamespace XmlNamespace
    {
        get => _xmlNamespace;
        init => _xmlNamespace = value is OpenEhrXmlNamespace.V2 or OpenEhrXmlNamespace.V1
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The XML namespace profile is not defined.");
    }
}
