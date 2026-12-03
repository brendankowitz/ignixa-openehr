// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A unary operator of an assertion expression (AOM <c>EXPR_UNARY_OPERATOR</c>).</summary>
/// <param name="ResultType">The result type as written in <c>type</c>.</param>
/// <param name="OperatorCode">The AOM <c>OPERATOR_KIND</c> code, such as 2010 for <c>not</c>.</param>
/// <param name="PrecedenceOverridden">Whether the expression was parenthesised.</param>
/// <param name="Operand">The operand.</param>
public sealed record ExprUnaryOperator(string ResultType, int OperatorCode, bool PrecedenceOverridden, ExprItem Operand)
    : ExprItem(ResultType);
