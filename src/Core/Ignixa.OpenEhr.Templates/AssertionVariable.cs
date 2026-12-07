// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A variable declared by an assertion (AOM <c>ASSERTION_VARIABLE</c>).</summary>
/// <param name="Name">The variable name.</param>
/// <param name="Definition">The variable definition, as written.</param>
public sealed record AssertionVariable(string Name, string Definition);
