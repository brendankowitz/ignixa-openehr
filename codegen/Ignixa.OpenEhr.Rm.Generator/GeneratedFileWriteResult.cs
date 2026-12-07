// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator;

/// <param name="Written">Generated files written (every generated file is written on every run).</param>
/// <param name="StaleDeleted">Existing <c>*.cs</c> files deleted whose exact path the generator no longer produces.</param>
public sealed record GeneratedFileWriteResult(int Written, int StaleDeleted);
