// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>The simplified data template formats a COMPOSITION can be exchanged in, besides canonical JSON and XML.</summary>
public enum OpenEhrSimplifiedFormat
{
    /// <summary>FLAT: one JSON object of path-like keys and values, <c>application/openehr.wt.flat+json</c>.</summary>
    Flat,

    /// <summary>STRUCTURED: nested JSON objects and arrays, <c>application/openehr.wt.structured+json</c>.</summary>
    Structured,
}
