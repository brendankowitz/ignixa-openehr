// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>
/// The media types of the ITS-REST 1.1.0 representations (overview, "Data representation"). Naming one here does not make
/// any route produce or consume it: each route declares its own (<see cref="OpenEhrMediaTypesMetadata"/>).
/// </summary>
public static class OpenEhrMediaTypes
{
    /// <summary>Canonical JSON (ITS-JSON), the default representation.</summary>
    public const string Json = "application/json";

    /// <summary>Canonical XML (ITS-XML).</summary>
    public const string Xml = "application/xml";

    /// <summary>A web template.</summary>
    public const string WebTemplate = "application/openehr.wt+json";

    /// <summary>The flat format of a composition (simplified data template).</summary>
    public const string FlatWebTemplate = "application/openehr.wt.flat+json";

    /// <summary>The structured format of a composition (simplified data template).</summary>
    public const string StructuredWebTemplate = "application/openehr.wt.structured+json";
}
