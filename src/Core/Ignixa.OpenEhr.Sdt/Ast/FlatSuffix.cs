// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>One attribute suffix of a key, after <c>|</c>, such as <c>magnitude</c>, <c>_type</c> or <c>id:1</c>.</summary>
public sealed class FlatSuffix
{
    /// <param name="name">A <c>word</c> or <c>_type</c>.</param>
    /// <param name="index">The index after <c>:</c>, or <see langword="null"/> when there is none.</param>
    /// <param name="span">The suffix after its <c>|</c>, through its index.</param>
    /// <param name="indexSpan">The digits of the index; given exactly when <paramref name="index"/> is.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a suffix name, or the index span does not match the index.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
    public FlatSuffix(string name, int? index, SdtSpan span, SdtSpan? indexSpan)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!FlatKeySyntax.IsSuffixName(name))
        {
            throw new ArgumentException("The name is not a valid suffix name.", nameof(name));
        }

        if (index is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index), "An index is not negative.");
        }

        if (index.HasValue != indexSpan.HasValue)
        {
            throw new ArgumentException("An index span is given exactly when an index is.", nameof(indexSpan));
        }

        Name = name;
        Index = index;
        Span = span;
        IndexSpan = indexSpan;
    }

    /// <summary>Gets the suffix name: a <c>word</c> or <c>_type</c>.</summary>
    public string Name { get; }

    /// <summary>Gets the index after <c>:</c>, or <see langword="null"/> when there is none.</summary>
    public int? Index { get; }

    /// <summary>Gets the suffix after its <c>|</c>, through its index.</summary>
    public SdtSpan Span { get; }

    /// <summary>Gets the digits of the index, or <see langword="null"/> when there is none.</summary>
    public SdtSpan? IndexSpan { get; }

    /// <summary>Calls <see cref="IFlatKeyExpressionVisitor{TContext, TOutput}.VisitSuffix"/>.</summary>
    public TOutput Accept<TContext, TOutput>(IFlatKeyExpressionVisitor<TContext, TOutput> visitor, TContext context)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return visitor.VisitSuffix(this, context);
    }

    /// <summary>Returns the suffix as it is spelled in a key, without its <c>|</c>.</summary>
    public override string ToString() => Name + (Index is { } index ? ":" + index.ToString(CultureInfo.InvariantCulture) : string.Empty);
}
