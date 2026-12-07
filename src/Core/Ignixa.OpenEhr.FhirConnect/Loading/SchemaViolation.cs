// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>One readable schema problem.</summary>
/// <param name="Code">The issue code (<c>unknown-key</c>, <c>missing-key</c> or <c>schema</c>).</param>
/// <param name="Pointer">The offending node; for a missing key, the object that should contain it.</param>
/// <param name="Message">The issue message.</param>
/// <param name="UnknownKey">For an <c>additionalProperties: false</c> violation, the rejected key.</param>
internal sealed record SchemaViolation(string Code, string Pointer, string Message, string? UnknownKey = null);
