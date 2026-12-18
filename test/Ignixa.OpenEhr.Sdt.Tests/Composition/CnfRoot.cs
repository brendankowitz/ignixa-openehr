// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>A candidate root folder and the number of candidates it holds.</summary>
internal sealed record CnfRoot(string Path, int Candidates);
