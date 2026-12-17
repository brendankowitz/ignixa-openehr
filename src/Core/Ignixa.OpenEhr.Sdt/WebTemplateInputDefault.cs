// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>A template default for one input of a value node.</summary>
/// <param name="Suffix">The suffix of the input it presets (<c>magnitude</c>, <c>code</c>), or <see langword="null"/> for the node's own value.</param>
/// <param name="Value">The default value.</param>
internal sealed record WebTemplateInputDefault(string? Suffix, WebTemplateScalar Value);
