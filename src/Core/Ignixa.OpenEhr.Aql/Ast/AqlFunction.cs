// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// An AQL 1.1 built-in function other than the aggregates (<see cref="AqlAggregateFunction"/>).
/// <see cref="AqlFunctionCall.NameOf"/> gives the AQL spelling, such as <c>CONCAT_WS</c> for <see cref="ConcatWs"/>.
/// </summary>
public enum AqlFunction
{
    Length,
    Contains,
    Position,
    Substring,
    Concat,
    ConcatWs,
    Abs,
    Mod,
    Ceil,
    Floor,
    Round,
    CurrentDate,
    CurrentTime,
    CurrentDateTime,
    Now,
    CurrentTimezone,
    Terminology,
}
