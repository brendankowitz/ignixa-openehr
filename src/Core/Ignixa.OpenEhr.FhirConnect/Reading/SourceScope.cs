// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>The FHIR Connect variables of one mapping frame, each bound to an actual focus of the source.</summary>
/// <param name="Resource"><c>$resource</c>: the resource generating the current start or slot.</param>
/// <param name="FhirRoot"><c>$fhirRoot</c>: the current FHIR focus of the frame (the referenced resource inside <c>reference.mappings</c>).</param>
internal sealed record SourceScope(SourceElement Resource, SourceElement FhirRoot);
