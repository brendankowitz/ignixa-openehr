// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>The input defaults read from one template default value.</summary>
/// <param name="Defaults">The per-input defaults; never empty.</param>
/// <param name="Incomplete">
/// Whether the default holds a field the inputs do not carry (such as a quantity's precision or a coded value's text), so
/// applying <paramref name="Defaults"/> loses part of it.
/// </param>
internal sealed record WebTemplateDefaultMapping(IReadOnlyList<WebTemplateInputDefault> Defaults, bool Incomplete);
