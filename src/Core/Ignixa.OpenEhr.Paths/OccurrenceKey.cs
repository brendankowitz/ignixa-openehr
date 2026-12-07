// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// An ordinal key for the innermost repeatable node on a binding path. When supplied, <paramref name="Parent"/>
/// keys the next repeatable ancestor, continuing outward. Earlier unkeyed ancestors use their default occurrence.
/// </summary>
public sealed record OccurrenceKey(string Value, OccurrenceKey? Parent = null);
