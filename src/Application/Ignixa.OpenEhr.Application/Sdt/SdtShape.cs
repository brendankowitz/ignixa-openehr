// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>The simplified format of a composition body (ITS-REST Simplified Formats).</summary>
public enum SdtShape
{
    /// <summary>FLAT: one JSON object of path keys (<c>application/openehr.wt.flat+json</c>).</summary>
    Flat,

    /// <summary>STRUCTURED: the same fields nested by occurrence (<c>application/openehr.wt.structured+json</c>).</summary>
    Structured,
}
