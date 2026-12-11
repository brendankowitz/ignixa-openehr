// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

internal static class SqlArchetypeNodeId
{
    // Round-trip one predicate through the path grammar so extra segments, predicates or whitespace are refused.
    public static bool IsValid(string value) =>
        ArchetypePath.TryParse("/n[" + value + "]", out ArchetypePath? path)
        && path.Segments is [{ Attribute: "n", Predicates: [NodeIdPredicate predicate] }]
        && string.Equals(predicate.Value, value, StringComparison.Ordinal);
}
