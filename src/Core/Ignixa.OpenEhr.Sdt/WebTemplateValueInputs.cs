// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The inputs of a value node and, for a proportion, its allowed proportion types.</summary>
/// <param name="Inputs">The inputs, in the order they are written.</param>
/// <param name="ProportionTypes">The allowed proportion kinds (<c>ratio</c>, <c>percent</c>, ...); empty for other types.</param>
internal sealed record WebTemplateValueInputs(IReadOnlyList<WebTemplateInput> Inputs, IReadOnlyList<string> ProportionTypes);
