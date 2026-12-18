// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>
/// A parsed FLAT field key: a composition key (<see cref="FlatCompositionKey"/>) or a context key
/// (<see cref="FlatContextKey"/>). Keys are immutable and validate their syntax on construction, so any instance,
/// parsed or built in code, spells a key the grammar accepts. The hierarchy is closed.
/// </summary>
/// <remarks>
/// Syntax only: a key that parses is not known to address anything. Limits of <see cref="SdtFormatOptions"/> are applied
/// by the parser, not by construction.
/// </remarks>
public abstract class FlatKeyExpression
{
    private protected FlatKeyExpression(SdtSpan span)
    {
        Span = span;
    }

    /// <summary>Gets the whole key, in UTF-16 code units of the decoded key.</summary>
    public SdtSpan Span { get; }

    /// <summary>
    /// Calls the <paramref name="visitor"/> method for this key's own type and returns its result. The key does not walk
    /// its parts; that is the visitor's choice (see <see cref="DefaultFlatKeyExpressionVisitor{TContext, TOutput}"/>).
    /// </summary>
    public abstract TOutput Accept<TContext, TOutput>(IFlatKeyExpressionVisitor<TContext, TOutput> visitor, TContext context);
}
