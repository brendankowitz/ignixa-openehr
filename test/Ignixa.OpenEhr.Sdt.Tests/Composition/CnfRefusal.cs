// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>The exact refusal of writing a candidate, and every piece of its content that causes one.</summary>
internal sealed record CnfRefusal(string Code, string Path, IReadOnlyList<CnfRefusalCause> Causes, string Retained);
