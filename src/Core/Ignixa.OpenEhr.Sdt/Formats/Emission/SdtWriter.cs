// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Emission;

/// <summary>The write pipeline of both shapes.</summary>
internal static class SdtWriter
{
    public static JsonElement Write(Composition composition, WebTemplate template, SdtFormatOptions? options, SdtShape shape)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(template);
        throw new NotImplementedException("Writing is the next step of slice 5.");
    }
}
