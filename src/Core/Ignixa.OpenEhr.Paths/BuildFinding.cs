// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>A pending route or shape failure. May be discarded without rendering either field.</summary>
internal sealed record BuildFinding(DiagnosticPath Path, DiagnosticText Description);
