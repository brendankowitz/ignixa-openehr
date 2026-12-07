// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A binary operator of an assertion expression (AOM <c>EXPR_BINARY_OPERATOR</c>).</summary>
/// <param name="ResultType">The result type as written in <c>type</c>.</param>
/// <param name="OperatorCode">The AOM <c>OPERATOR_KIND</c> code, such as 2007 for <c>matches</c>.</param>
/// <param name="PrecedenceOverridden">Whether the expression was parenthesised.</param>
/// <param name="LeftOperand">The left operand.</param>
/// <param name="RightOperand">The right operand.</param>
public sealed record ExprBinaryOperator(string ResultType, int OperatorCode, bool PrecedenceOverridden, ExprItem LeftOperand, ExprItem RightOperand)
    : ExprItem(ResultType);
