// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>A result set column: its name and, for a path projection, the AQL path.</summary>
public sealed record OpenEhrResultColumn(string Name, string? Path);
