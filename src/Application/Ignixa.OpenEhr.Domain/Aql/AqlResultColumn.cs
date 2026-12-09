// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Aql;

/// <summary>
/// A result column. Named <c>AqlResultColumn</c> to stay distinct from the AST's <c>AqlColumn</c> in
/// <c>Ignixa.OpenEhr.Aql.Ast</c>.
/// </summary>
public sealed record AqlResultColumn(string Name, string? Path);
