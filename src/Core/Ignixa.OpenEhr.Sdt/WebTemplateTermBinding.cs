// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>A mapping of a node to a term in an external terminology.</summary>
/// <param name="Value">The bound term, written as <c>[terminology::code]</c>.</param>
/// <param name="TerminologyId">The terminology the term belongs to.</param>
public sealed record WebTemplateTermBinding(string Value, string TerminologyId);
