// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Construction;
using Ignixa.OpenEhr.Sdt.Formats.Emission;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The STRUCTURED format (Simplified Formats 4.4). Stateless and thread-safe: every call owns its own state.</summary>
public sealed class StructuredFormat : IStructuredFormat
{
    /// <inheritdoc/>
    public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
        SdtReader.Read(input, webTemplate, options, SdtShape.Structured);

    /// <inheritdoc/>
    public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
        SdtWriter.Write(composition, webTemplate, options, SdtShape.Structured);
}
