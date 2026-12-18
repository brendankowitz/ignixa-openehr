// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>
/// One row of a compact identifier list, <c>issuer::assigner::id::type</c>. An empty optional component of the text is
/// <see langword="null"/> here.
/// </summary>
public sealed class FlatIdentifierRow
{
    /// <param name="issuer">The issuer, or <see langword="null"/> when absent.</param>
    /// <param name="assigner">The assigner, or <see langword="null"/> when absent.</param>
    /// <param name="id">The identifier; required.</param>
    /// <param name="type">The identifier type, or <see langword="null"/> when absent.</param>
    /// <param name="span">The whole row in the compact text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="id"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A component is empty, holds <c>:</c> or <c>;</c>, or is not well-formed UTF-16.
    /// </exception>
    public FlatIdentifierRow(string? issuer, string? assigner, string id, string? type, SdtSpan span)
    {
        ArgumentNullException.ThrowIfNull(id);
        Issuer = Optional(issuer, nameof(issuer));
        Assigner = Optional(assigner, nameof(assigner));
        Id = Optional(id, nameof(id))!;
        Type = Optional(type, nameof(type));
        Span = span;
    }

    /// <summary>Gets the issuer, or <see langword="null"/> when absent.</summary>
    public string? Issuer { get; }

    /// <summary>Gets the assigner, or <see langword="null"/> when absent.</summary>
    public string? Assigner { get; }

    /// <summary>Gets the identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the identifier type, or <see langword="null"/> when absent.</summary>
    public string? Type { get; }

    /// <summary>Gets the whole row in the compact text.</summary>
    public SdtSpan Span { get; }

    /// <summary>Calls <see cref="IFlatKeyExpressionVisitor{TContext, TOutput}.VisitIdentifierRow"/>.</summary>
    public TOutput Accept<TContext, TOutput>(IFlatKeyExpressionVisitor<TContext, TOutput> visitor, TContext context)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return visitor.VisitIdentifierRow(this, context);
    }

    /// <summary>Returns the row in compact form.</summary>
    public override string ToString() => $"{Issuer}::{Assigner}::{Id}::{Type}";

    private static string? Optional(string? component, string parameterName) =>
        component is null || FlatIdentifierSyntax.IsComponent(component)
            ? component
            : throw new ArgumentException("A component is non-empty well-formed text without ':' or ';'.", parameterName);
}
