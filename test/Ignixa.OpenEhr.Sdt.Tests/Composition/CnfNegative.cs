// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>A negative fixture: <c>malformed</c> (not JSON) or <c>missing-opt</c> (no OPT declares its template id).</summary>
internal sealed record CnfNegative(string Source, string Kind, string Note, string? TemplateId = null);
