// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// The published Ignixa.FhirPath syntax-tree node kinds, one per visitor method. Several node classes derive from
/// <c>FunctionCallExpression</c>, so a node's kind is its visitor dispatch, not a type test.
/// </summary>
internal enum PublishedExpressionKind
{
    Scope,
    Binary,
    Unary,
    FunctionCall,
    Child,
    Constant,
    Identifier,
    Variable,
    Indexer,
    Parenthesized,
    Quantity,
    Empty,
    PropertyAccess,
    InstanceSelector,
}
