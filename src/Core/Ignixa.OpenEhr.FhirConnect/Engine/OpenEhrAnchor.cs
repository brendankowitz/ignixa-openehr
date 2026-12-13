// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>The FHIR Connect variable an openEHR path of a mapping or condition starts from.</summary>
internal enum OpenEhrAnchor
{
    /// <summary><c>$composition</c>: the composition root.</summary>
    Composition,

    /// <summary><c>$archetype</c>: the root node of the current model's archetype (the start content item, or the slot node).</summary>
    Archetype,

    /// <summary><c>$openehrRoot</c> (any case), a relative path, or a path with a leading <c>/</c>: the preceding occurrence.</summary>
    OpenEhrRoot,

    /// <summary><c>$reference</c>: the mapping only hops to a referenced resource; it selects the preceding occurrence.</summary>
    Reference,
}
