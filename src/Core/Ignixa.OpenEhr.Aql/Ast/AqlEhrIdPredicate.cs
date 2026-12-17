// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// The EHR id constraint on <c>EHR</c>: always <c>ehr_id/value = value</c>, where value is a string or parameter.
/// Kept distinct from node predicates so the EHR scope is explicit. <see cref="Implicit"/> builds the predicate a
/// downstream caller binds from context (such as the REST <c>ehr_id</c> path segment) when the query has none.
/// </summary>
public sealed class AqlEhrIdPredicate : AqlNode
{
    public AqlEhrIdPredicate(AqlPath path, AqlOperand value, AqlPosition position)
        : this(path, value, isImplicit: false, position)
    {
    }

    private AqlEhrIdPredicate(AqlPath path, AqlOperand value, bool isImplicit, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!path.IsPlainPath("ehr_id", "value"))
        {
            throw new ArgumentException("The EHR id predicate path is ehr_id/value.", nameof(path));
        }

        if (value is not (AqlStringLiteral or AqlParameter))
        {
            throw new ArgumentException("The EHR id value is a string or parameter.", nameof(value));
        }

        Path = path;
        Value = value;
        IsImplicit = isImplicit;
    }

    public AqlPath Path { get; }

    public AqlOperand Value { get; }

    /// <summary>True when bound from context rather than written in the query.</summary>
    public bool IsImplicit { get; }

    /// <summary>Creates an EHR id predicate bound from context, positioned at <see cref="AqlPosition.None"/>.</summary>
    public static AqlEhrIdPredicate Implicit(AqlOperand value)
    {
        AqlPath path = new AqlPath(
            [new AqlPathSegment("ehr_id", null, AqlPosition.None), new AqlPathSegment("value", null, AqlPosition.None)],
            AqlPosition.None);
        return new AqlEhrIdPredicate(path, value, isImplicit: true, AqlPosition.None);
    }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitEhrIdPredicate(this, context);

    public override string ToString() => $"[{Path}={Value}]";
}
