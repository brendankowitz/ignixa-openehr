// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>Where an element was read from: the source path as supplied and its 1-based line and column.</summary>
public sealed record SourceLocation(string File, int Line, int Column);
