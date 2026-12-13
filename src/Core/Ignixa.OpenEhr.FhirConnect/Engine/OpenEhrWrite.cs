// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>One typed value for a FHIR → openEHR target.</summary>
/// <param name="Target">
/// The target: a leaf, a managed field, or an occurrence that takes a value (an ELEMENT, whose <c>value</c> it fills,
/// or an event, whose <c>time</c> a <c>DV_DATE_TIME</c> fills).
/// </param>
/// <param name="Value">
/// A whole RM value, typically from the data-type converter. The plan keeps the reference until the build, which copies
/// it; keep it unchanged until then.
/// </param>
internal sealed record OpenEhrWrite(OpenEhrTarget Target, object Value);
