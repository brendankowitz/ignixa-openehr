// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text;

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>
/// A composition field key, <c>root{/segment}{|suffix}</c>, such as
/// <c>vital_signs/body_temperature:0/any_event:0/temperature|magnitude</c>.
/// </summary>
public sealed class FlatCompositionKey : FlatKeyExpression
{
    /// <param name="root">The composition root: a web template id without an index.</param>
    /// <param name="segments">The path segments after the root, in key order.</param>
    /// <param name="suffixes">The attribute suffixes, in key order.</param>
    /// <param name="span">The whole key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The root is an RM attribute or has an index, or a list is uninitialized or holds a <see langword="null"/> element.
    /// </exception>
    public FlatCompositionKey(FlatSegment root, ImmutableArray<FlatSegment> segments, ImmutableArray<FlatSuffix> suffixes, SdtSpan span)
        : base(span)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.IsRmAttribute || root.Index is not null)
        {
            throw new ArgumentException("A composition root is a web template id without an index.", nameof(root));
        }

        Root = root;
        Segments = FlatNodes.Elements(segments, nameof(segments));
        Suffixes = FlatNodes.Elements(suffixes, nameof(suffixes));
    }

    /// <summary>Gets the composition root.</summary>
    public FlatSegment Root { get; }

    /// <summary>Gets the path segments after the root, in key order.</summary>
    public ImmutableArray<FlatSegment> Segments { get; }

    /// <summary>Gets the attribute suffixes, in key order.</summary>
    public ImmutableArray<FlatSuffix> Suffixes { get; }

    /// <inheritdoc />
    public override TOutput Accept<TContext, TOutput>(IFlatKeyExpressionVisitor<TContext, TOutput> visitor, TContext context)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return visitor.VisitCompositionKey(this, context);
    }

    /// <summary>Returns the key as it is spelled.</summary>
    public override string ToString()
    {
        var builder = new StringBuilder().Append(Root);
        foreach (FlatSegment segment in Segments)
        {
            builder.Append('/').Append(segment);
        }

        return builder.AppendSuffixes(Suffixes).ToString();
    }
}
