// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A leaf of an assertion expression (AOM <c>EXPR_LEAF</c>). Its item is either a primitive constraint
/// (<see cref="ItemConstraint"/>, when the item's <c>xsi:type</c> is an openEHR primitive such as
/// <c>C_STRING</c>) or a plain value (<see cref="ItemText"/>, such as <c>archetype_id/value</c>).
/// </summary>
/// <param name="ResultType">The leaf's result type as written in <c>type</c>.</param>
/// <param name="ItemTypeName">The item's <c>xsi:type</c> exactly as written (for example <c>xs:string</c>), or <see langword="null"/>.</param>
/// <param name="ItemText">The item's text when it is a plain value; otherwise <see langword="null"/>.</param>
/// <param name="ItemConstraint">The item's constraint when it is an openEHR primitive; otherwise <see langword="null"/>.</param>
/// <param name="ReferenceType">The reference type as written, such as <c>attribute</c> or <c>constraint</c>.</param>
public sealed record ExprLeaf(string ResultType, string? ItemTypeName, string? ItemText, CPrimitive? ItemConstraint, string ReferenceType)
    : ExprItem(ResultType);
