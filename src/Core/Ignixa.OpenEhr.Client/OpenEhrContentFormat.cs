// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>The representation an <see cref="OpenEhrClient"/> sends RM objects in and asks for them back in.</summary>
public enum OpenEhrContentFormat
{
    /// <summary>Canonical JSON. The default.</summary>
    Json,

    /// <summary>
    /// Canonical XML: RM request bodies are sent as <c>application/xml</c>, and RM reads and representation writes accept XML
    /// first and JSON as a fallback.
    /// </summary>
    Xml,
}
