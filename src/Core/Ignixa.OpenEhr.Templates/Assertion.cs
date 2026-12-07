// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A slot assertion (AOM <c>ASSERTION</c>). <see cref="Expression"/> is authoritative; the string
/// expression is an optional rendering and is absent in some templates.
/// </summary>
/// <param name="Tag">The optional tag.</param>
/// <param name="StringExpression">The optional textual form, such as <c>archetype_id/value matches {/.../}</c>.</param>
/// <param name="Expression">The structured expression tree.</param>
/// <param name="Variables">The assertion variables, in document order.</param>
public sealed record Assertion(string? Tag, string? StringExpression, ExprItem Expression, IReadOnlyList<AssertionVariable> Variables);
