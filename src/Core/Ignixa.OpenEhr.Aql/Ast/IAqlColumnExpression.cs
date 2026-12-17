// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A SELECT column expression: <see cref="AqlIdentifiedPath"/>, <see cref="AqlAggregate"/>,
/// <see cref="AqlFunctionCall"/>, or <see cref="AqlLiteral"/> (including <see cref="AqlNullLiteral"/>).
/// </summary>
public interface IAqlColumnExpression
{
    AqlPosition Position { get; }
}
