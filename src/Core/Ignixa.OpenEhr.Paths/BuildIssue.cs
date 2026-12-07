// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>An error at a requested binding or write path, or at a field that could not be completed.</summary>
public sealed record BuildIssue(string Path, string Message);
