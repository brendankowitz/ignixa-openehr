// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>The variable a FHIR path starts from.</summary>
internal enum FhirAnchor
{
    /// <summary><c>$resource</c>: the root of the resource being written.</summary>
    Resource,

    /// <summary><c>$fhirRoot</c>, or no variable: the preceding occurrence.</summary>
    FhirRoot,
}
