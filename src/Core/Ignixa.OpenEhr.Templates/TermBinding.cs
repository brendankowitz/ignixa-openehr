// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A binding of an at-code to an external terminology code.</summary>
/// <param name="Terminology">The terminology of the binding set, such as <c>SNOMED-CT</c>.</param>
/// <param name="Code">The bound at-code.</param>
/// <param name="Value">The external code.</param>
public sealed record TermBinding(string Terminology, string Code, CodePhrase Value);
