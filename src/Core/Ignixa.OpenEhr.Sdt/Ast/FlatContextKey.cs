// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text;
using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>A context key, <c>ctx/field{|suffix}</c>, such as <c>ctx/language</c> or <c>ctx/participation_name:1</c>.</summary>
public sealed class FlatContextKey : FlatKeyExpression
{
    /// <param name="field">The context field after <c>ctx/</c>: a <c>word</c> with an optional index.</param>
    /// <param name="suffixes">The attribute suffixes, in key order.</param>
    /// <param name="span">The whole key, including <c>ctx/</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The field is an RM attribute or not a <c>word</c>, or the list is uninitialized or holds a <see langword="null"/> element.
    /// </exception>
    public FlatContextKey(FlatSegment field, ImmutableArray<FlatSuffix> suffixes, SdtSpan span)
        : base(span)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.IsRmAttribute || !FlatKeySyntax.IsWord(field.Name))
        {
            throw new ArgumentException("A context field is a word.", nameof(field));
        }

        Field = field;
        Suffixes = FlatNodes.Elements(suffixes, nameof(suffixes));
    }

    /// <summary>Gets the context field after <c>ctx/</c>.</summary>
    public FlatSegment Field { get; }

    /// <summary>Gets the attribute suffixes, in key order.</summary>
    public ImmutableArray<FlatSuffix> Suffixes { get; }

    /// <inheritdoc />
    public override TOutput Accept<TContext, TOutput>(IFlatKeyExpressionVisitor<TContext, TOutput> visitor, TContext context)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return visitor.VisitContextKey(this, context);
    }

    /// <summary>Returns the key as it is spelled.</summary>
    public override string ToString() =>
        new StringBuilder(FlatKeySyntax.ContextPrefix).Append('/').Append(Field).AppendSuffixes(Suffixes).ToString();
}
