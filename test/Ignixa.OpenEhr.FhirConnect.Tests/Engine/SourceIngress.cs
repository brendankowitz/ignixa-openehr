// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>The three ways a source reaches <c>FhirConnectEngine.ToOpenEhr</c>.</summary>
public enum SourceIngress
{
    /// <summary>A parsed <c>ResourceJsonNode</c>.</summary>
    Node,

    /// <summary>Raw UTF-8 bytes.</summary>
    Utf8,

    /// <summary>A <c>JsonElement</c>.</summary>
    Element,
}
