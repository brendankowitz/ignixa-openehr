// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>What one generation used of each limit, kept with the web template for diagnostics.</summary>
/// <param name="Nodes">Nodes created, counting collapsed and synthetic nodes and input list items.</param>
/// <param name="WorkUnits">Work units charged.</param>
/// <param name="TextCharacters">UTF-16 code units of generated text.</param>
/// <param name="Depth">The deepest nesting reached, counting collapsed levels and expanded references.</param>
/// <param name="ReferenceHops">The most internal references one resolution followed, or 0 when there were none.</param>
internal sealed record WebTemplateUsage(int Nodes, int WorkUnits, long TextCharacters, int Depth, int ReferenceHops);
