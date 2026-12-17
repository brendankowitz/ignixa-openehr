// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// <c>path MATCHES {uri}</c>: true when the value is in the terminology subset the URI names, such as
/// <c>terminology://snomed-ct/hierarchy?rootConceptId=50043002</c>. The URI is a scheme (a letter, then letters,
/// digits, '+', '.', or '-'), a colon, and at least one further character; it holds no whitespace or '}', so it
/// renders unquoted and reads back whole. A '%' starts a percent escape of two hex digits.
/// </summary>
public sealed class AqlMatchesUri : AqlCondition
{
    public AqlMatchesUri(AqlIdentifiedPath left, string uri, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (!AqlSyntax.IsMatchesUri(uri))
        {
            // The text is not echoed: a rejected URI can carry data the caller must not see in a log or an error.
            throw new ArgumentException("Not a MATCHES URI: an absolute URI with a scheme and ':', no whitespace or '}', and valid percent escapes.", nameof(uri));
        }

        Left = left;
        Uri = uri;
    }

    public AqlIdentifiedPath Left { get; }

    public string Uri { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitMatchesUri(this, context);

    internal override string Render() => $"{Left} MATCHES {{{Uri}}}";
}
