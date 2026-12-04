// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A node of an assertion expression tree (AOM <c>EXPR_ITEM</c>).</summary>
/// <param name="ResultType">The expression's result type as written in <c>type</c>, such as <c>Boolean</c> or <c>String</c>.</param>
public abstract record ExprItem(string ResultType);
