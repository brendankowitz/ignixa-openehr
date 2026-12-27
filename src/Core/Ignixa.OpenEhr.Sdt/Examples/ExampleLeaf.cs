// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// One field of a value: an optional child node below the value node (an interval's <c>lower</c>), the suffix
/// (<see langword="null"/> for the bare value) and the JSON value.
/// </summary>
internal sealed record ExampleLeaf(string? Child, string? Suffix, SdtValueToken Value);
