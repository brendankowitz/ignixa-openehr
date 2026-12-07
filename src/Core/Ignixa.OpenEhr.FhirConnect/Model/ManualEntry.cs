// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>One <c>path</c>/<c>value</c> pair of a manual mapping; scalar values are kept as their text.</summary>
/// <param name="Path">The path to set; never null.</param>
/// <param name="Value">The value to set; null when the file gives an explicit null (<c>value: null</c> or an empty <c>value:</c>).</param>
public sealed record ManualEntry(string Path, string? Value);
