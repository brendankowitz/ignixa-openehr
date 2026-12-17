// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>One <c>/attribute[node id,'name']</c> step of an <see cref="OraclePath"/>; node id and name are optional.</summary>
internal sealed record OraclePathSegment(string Attribute, string? NodeId, string? Name)
{
    public string Canonical => (NodeId, Name) switch
    {
        (null, _) => "/" + Attribute,
        (_, null) => $"/{Attribute}[{NodeId}]",
        _ => $"/{Attribute}[{NodeId},'{Name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}']",
    };
}
