// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>
/// One segment of a key, such as <c>any_event:0</c> or <c>_link:0</c>: the composition root, a path segment or the
/// field of a context key.
/// </summary>
public sealed class FlatSegment
{
    /// <param name="name">The name as supplied, without the <c>_</c> marker of an RM attribute.</param>
    /// <param name="isRmAttribute">True for an <c>_</c> segment: an RM attribute name rather than a web template id.</param>
    /// <param name="index">The occurrence index after <c>:</c>, or <see langword="null"/> when there is none.</param>
    /// <param name="span">The whole segment, from its marker or first character through its index.</param>
    /// <param name="indexSpan">The digits of the index; given exactly when <paramref name="index"/> is.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is not an <c>id</c> (or, for an RM attribute, a <c>word</c>), or the index span does not
    /// match the index.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
    public FlatSegment(string name, bool isRmAttribute, int? index, SdtSpan span, SdtSpan? indexSpan)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!(isRmAttribute ? FlatKeySyntax.IsWord(name) : FlatKeySyntax.IsId(name)))
        {
            throw new ArgumentException("The name is not a valid segment name.", nameof(name));
        }

        if (index is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index), "An occurrence index is not negative.");
        }

        if (index.HasValue != indexSpan.HasValue)
        {
            throw new ArgumentException("An index span is given exactly when an index is.", nameof(indexSpan));
        }

        Name = name;
        IsRmAttribute = isRmAttribute;
        Index = index;
        Span = span;
        IndexSpan = indexSpan;
    }

    /// <summary>Gets the name as supplied, without the <c>_</c> marker of an RM attribute.</summary>
    public string Name { get; }

    /// <summary>Gets a value indicating whether the segment is an <c>_</c> RM attribute name rather than a web template id.</summary>
    public bool IsRmAttribute { get; }

    /// <summary>Gets the occurrence index after <c>:</c>, or <see langword="null"/> when there is none.</summary>
    public int? Index { get; }

    /// <summary>Gets the whole segment, from its marker or first character through its index.</summary>
    public SdtSpan Span { get; }

    /// <summary>Gets the digits of the index, or <see langword="null"/> when there is none.</summary>
    public SdtSpan? IndexSpan { get; }

    /// <summary>Calls <see cref="IFlatKeyExpressionVisitor{TContext, TOutput}.VisitSegment"/>.</summary>
    public TOutput Accept<TContext, TOutput>(IFlatKeyExpressionVisitor<TContext, TOutput> visitor, TContext context)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return visitor.VisitSegment(this, context);
    }

    /// <summary>Returns the segment as it is spelled in a key, such as <c>_link:0</c>.</summary>
    public override string ToString() =>
        (IsRmAttribute ? "_" : string.Empty) + Name + (Index is { } index ? ":" + index.ToString(CultureInfo.InvariantCulture) : string.Empty);
}
