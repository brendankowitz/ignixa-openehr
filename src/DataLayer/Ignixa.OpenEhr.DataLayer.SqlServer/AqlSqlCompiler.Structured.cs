// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The rules for a structured value that is not a LOCATABLE, such as <c>c/context</c> or a DV_QUANTITY: its stored JSON
/// identifies it but is never compared, computed with or sorted by.
/// </summary>
internal sealed partial class AqlSqlCompiler
{
    /// <summary><paramref name="type"/> when a value of it is structured, as <see cref="ValueRef.Structured"/> defines, or null.</summary>
    private static AqlRmPathType? StructuredType(AqlRmPathType type, bool multiple) =>
        !multiple && type.IsObject && !type.HasLocatable ? type : null;

    /// <summary>
    /// Resolves an ORDER BY path. A whole value whose type the RM orders by one scalar is resolved as the path to that
    /// scalar, so it shares its key and its refusals; the whole value itself is then not read.
    /// </summary>
    private ValueRef Ordered(ref LoweringState state, AqlIdentifiedPath path)
    {
        LoweringState read = state;
        ValueRef reference = Resolve(ref read, path);
        if (reference.Structured?.OrderScalar is { } scalar)
        {
            AqlPath whole = path.Path!;
            var segment = new AqlPathSegment(scalar, null, whole.Position);
            var inner = new AqlIdentifiedPath(path.Variable, path.Predicate, new AqlPath(whole.Segments.Add(segment), whole.Position), path.Position);
            return Projected(ref state, inner, AqlFeature.OrderBy);
        }

        state = read;
        return RequireScalar(reference, path, AqlFeature.OrderBy);
    }

    /// <summary>
    /// The refusal of <paramref name="feature"/> over a structured value. It names only the attribute, which typing has
    /// matched to the RM: the rest of the path and the other operand hold text the caller wrote.
    /// </summary>
    private static AqlNotSupportedException StructuredValue(string attribute, AqlFeature feature) =>
        new(AqlUnsupportedReason.StructuredValue, $"'{attribute}' is a structured value, which {feature} does not support; use a scalar path inside it, such as /value or /magnitude.", feature)
        {
            IsFeaturePublic = true,
        };
}
